Option Strict On
Imports System.IO
Imports System.Net.Sockets
Imports System.Numerics
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json.Nodes
Imports System.Threading

Namespace Phone

    ''' <summary>The other side broke the rules, or is not who it should be. The connection is closed.</summary>
    Public Class ProtocolException
        Inherits Exception
        Public ReadOnly Property Code As String
        Public Sub New(code As String)
            MyBase.New(code)
            Me.Code = code
        End Sub
    End Class

    ''' <summary>The key pair of this device (ECDSA P-256). The public key is the device's identity.</summary>
    Public Class Identity
        Private ReadOnly _key As ECDsa
        Public ReadOnly Property PublicKey As Byte()
        Public ReadOnly Property Id As String

        Public Sub New(key As ECDsa)
            _key = key
            PublicKey = Curve.Raw(key.ExportParameters(False).Q)
            Id = IdOf(PublicKey)
        End Sub

        Public Shared Function Create() As Identity
            Return New Identity(ECDsa.Create(ECCurve.NamedCurves.nistP256))
        End Function

        ''' <summary>Reads the key from a file, or makes a new one. protect/unprotect: Windows' own encryption for this user.</summary>
        Public Shared Function LoadOrCreate(file As String, protect As Func(Of Byte(), Byte()), unprotect As Func(Of Byte(), Byte())) As Identity
            If IO.File.Exists(file) Then
                Try
                    Dim plain As Byte() = unprotect(IO.File.ReadAllBytes(file))
                    Dim k As ECDsa = ECDsa.Create()
                    k.ImportPkcs8PrivateKey(plain, Nothing)
                    CryptographicOperations.ZeroMemory(plain)
                    Return New Identity(k)
                Catch ex As Exception
                    Log.Write("The device key could not be read, making a new one", ex)
                End Try
            End If
            Dim fresh As ECDsa = ECDsa.Create(ECCurve.NamedCurves.nistP256)
            Dim raw As Byte() = fresh.ExportPkcs8PrivateKey()
            IO.File.WriteAllBytes(file, protect(raw))
            CryptographicOperations.ZeroMemory(raw)
            Return New Identity(fresh)
        End Function

        Public Shared Function IdOf(publicKey As Byte()) As String
            Return Convert.ToHexString(SHA256.HashData(publicKey)).ToLowerInvariant()
        End Function

        Public Function Sign(data As Byte()) As Byte()
            SyncLock _key
                Return _key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)
            End SyncLock
        End Function

        Public Shared Function Verify(publicKey As Byte(), data As Byte(), signature As Byte()) As Boolean
            Try
                Using k As ECDsa = ECDsa.Create(New ECParameters With {.Curve = ECCurve.NamedCurves.nistP256, .Q = Curve.FromRaw(publicKey)})
                    Return k.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)
                End Using
            Catch ex As CryptographicException
                Return False
            End Try
        End Function
    End Class

    ''' <summary>P-256 points as 65 bytes (4, X, Y). Points that are not on the curve are refused.</summary>
    Public Module Curve
        Private ReadOnly P As BigInteger = BigInteger.Parse("115792089210356248762697446949407573530086143415290314195533631308867097853951")
        Private ReadOnly B As BigInteger = BigInteger.Parse("41058363725152142129326129780047268409114441015993725554835256314039467401291")

        Public Function Raw(q As ECPoint) As Byte()
            Dim r(64) As Byte
            r(0) = 4
            q.X.CopyTo(r, 33 - q.X.Length)
            q.Y.CopyTo(r, 65 - q.Y.Length)
            Return r
        End Function

        Public Function FromRaw(data As Byte()) As ECPoint
            If data Is Nothing OrElse data.Length <> 65 OrElse data(0) <> 4 Then Throw New ProtocolException("key")
            Dim x As New BigInteger(data.AsSpan(1, 32), True, True), y As New BigInteger(data.AsSpan(33, 32), True, True)
            If x >= P OrElse y >= P Then Throw New ProtocolException("key")
            Dim right As BigInteger = (x * x * x - 3 * x + B) Mod P
            If right.Sign < 0 Then right += P
            If (y * y) Mod P <> right Then Throw New ProtocolException("key")
            Return New ECPoint With {.X = data.AsSpan(1, 32).ToArray(), .Y = data.AsSpan(33, 32).ToArray()}
        End Function
    End Module

    ''' <summary>
    ''' An encrypted connection between two devices. Fresh P-256 keys for every connection (ECDH), AES-256-GCM, and both sides
    ''' sign the whole exchange with their device key. The starter first sends only a hash of its key, so nobody in the middle
    ''' can choose keys that lead to the same 6-digit code on both screens.
    ''' </summary>
    Public Class SecureChannel
        Implements IDisposable

        Public Const MaxFrame As Integer = 1100000
        Public Const TypeJson As Byte = 1
        Public Const TypeData As Byte = 2
        Private Shared ReadOnly Magic As Byte() = Encoding.ASCII.GetBytes("SWALK1")

        Private ReadOnly _client As TcpClient
        Private ReadOnly _stream As Stream
        Private ReadOnly _writeGate As New Object()
        Private _send As AesGcm, _recv As AesGcm
        Private _sendNo As ULong, _recvNo As ULong
        Private _inBuf(65535) As Byte, _outBuf(65535) As Byte, _plain(65535) As Byte
        Private _closed As Integer

        Public Property PeerKey As Byte()
        Public Property PeerId As String = ""
        ''' <summary>Six digits, the same on both devices only if nobody is in the middle.</summary>
        Public Property Code As String = ""
        Public ReadOnly Property RemoteIp As String

        Private Sub New(client As TcpClient)
            _client = client
            client.NoDelay = True
            client.SendTimeout = 20000
            client.ReceiveTimeout = 20000
            _stream = client.GetStream()
            Dim ep = TryCast(client.Client.RemoteEndPoint, Net.IPEndPoint)
            RemoteIp = If(ep Is Nothing, "", If(ep.Address.IsIPv4MappedToIPv6, ep.Address.MapToIPv4(), ep.Address).ToString())
        End Sub

        Public ReadOnly Property IsClosed As Boolean
            Get
                Return Volatile.Read(_closed) <> 0
            End Get
        End Property

        ''' <summary>Runs the handshake. expectedId: the only device that is accepted (Nothing = any, the caller decides).</summary>
        Public Shared Function Open(client As TcpClient, starter As Boolean, me_ As Identity, expectedId As String) As SecureChannel
            Dim ch As New SecureChannel(client)
            ' a slow or silent stranger can't keep the connection for longer than this
            Using guard As New Timer(Sub() ch.Dispose(), Nothing, 10000, Timeout.Infinite)
                Try
                    ch.Handshake(starter, me_, expectedId)
                    Return ch
                Catch ex As Exception
                    ch.Dispose()
                    If TypeOf ex Is ProtocolException OrElse TypeOf ex Is IOException Then Throw
                    Throw New IOException("handshake", ex)
                End Try
            End Using
        End Function

        Private Shared Function Join(ParamArray parts As Byte()()) As Byte()
            Dim ms As New MemoryStream()
            For Each x In parts
                ms.Write(x, 0, x.Length)
            Next
            Return ms.ToArray()
        End Function

        Private Shared Function Label(s As String) As Byte()
            Return Encoding.ASCII.GetBytes(s)
        End Function

        Private Sub Handshake(starter As Boolean, me_ As Identity, expectedId As String)
            Using eph As ECDiffieHellman = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256)
                Dim myPoint As Byte() = Curve.Raw(eph.ExportParameters(False).Q)
                Dim myRnd As Byte() = RandomNumberGenerator.GetBytes(32)
                Dim m1, m2, m3, other As Byte()
                If starter Then
                    m1 = Join(Magic, SHA256.HashData(Join(Label("ShapeWalk commit 1"), myPoint, myRnd)))
                    WritePlain(m1)
                    m2 = ReadPlain(Magic.Length + 97)
                    If Not m2.AsSpan(0, Magic.Length).SequenceEqual(Magic) Then Throw New ProtocolException("version")
                    other = m2.AsSpan(Magic.Length, 65).ToArray()
                    m3 = Join(myPoint, myRnd)
                    WritePlain(m3)
                Else
                    m1 = ReadPlain(Magic.Length + 32)
                    If Not m1.AsSpan(0, Magic.Length).SequenceEqual(Magic) Then Throw New ProtocolException("version")
                    m2 = Join(Magic, myPoint, myRnd)
                    WritePlain(m2)
                    m3 = ReadPlain(97)
                    other = m3.AsSpan(0, 65).ToArray()
                    If Not CryptographicOperations.FixedTimeEquals(SHA256.HashData(Join(Label("ShapeWalk commit 1"), m3)), m1.AsSpan(Magic.Length)) Then Throw New ProtocolException("commit")
                End If
                Dim th As Byte() = SHA256.HashData(Join(Label("ShapeWalk transcript 1"), m1, m2, m3))
                Dim secret As Byte()
                Using o As ECDiffieHellman = ECDiffieHellman.Create(New ECParameters With {.Curve = ECCurve.NamedCurves.nistP256, .Q = Curve.FromRaw(other)})
                    secret = eph.DeriveRawSecretAgreement(o.PublicKey)
                End Using
                Dim keys As Byte() = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 64, th, Label("ShapeWalk keys 1"))
                CryptographicOperations.ZeroMemory(secret)
                Dim kStart As New AesGcm(keys.AsSpan(0, 32), 16), kAnswer As New AesGcm(keys.AsSpan(32, 32), 16)
                CryptographicOperations.ZeroMemory(keys)
                _send = If(starter, kStart, kAnswer)
                _recv = If(starter, kAnswer, kStart)
                Dim c As Byte() = SHA256.HashData(Join(Label("ShapeWalk code 1"), th))
                Dim n As UInteger = Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(c) Mod 1000000UI
                Code = n.ToString("000 000", Globalization.CultureInfo.InvariantCulture)

                Dim mine As Byte() = Join(me_.PublicKey, me_.Sign(Join(Label(If(starter, "ShapeWalk starter 1", "ShapeWalk answer 1")), th, me_.PublicKey)))
                If starter Then
                    ReadIdentity("ShapeWalk answer 1", th, expectedId)
                    WriteFrame(0, mine, 0, mine.Length)
                Else
                    WriteFrame(0, mine, 0, mine.Length)
                    ReadIdentity("ShapeWalk starter 1", th, expectedId)
                End If
            End Using
        End Sub

        Private Sub ReadIdentity(lab As String, th As Byte(), expectedId As String)
            Dim f As Frame = ReadFrame()
            If f.Type <> 0 OrElse f.Length < 66 OrElse f.Length > 200 Then Throw New ProtocolException("identity")
            Dim pub As Byte() = f.Data.AsSpan(f.Offset, 65).ToArray()
            Dim sig As Byte() = f.Data.AsSpan(f.Offset + 65, f.Length - 65).ToArray()
            Curve.FromRaw(pub)
            If Not Identity.Verify(pub, Join(Label(lab), th, pub), sig) Then Throw New ProtocolException("identity")
            PeerKey = pub
            PeerId = Identity.IdOf(pub)
            If expectedId IsNot Nothing AndAlso PeerId <> expectedId Then Throw New ProtocolException("identity")
        End Sub

        Private Sub WritePlain(data As Byte())
            Dim b(data.Length + 3) As Byte
            Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(b, data.Length)
            data.CopyTo(b, 4)
            _stream.Write(b, 0, b.Length)
        End Sub

        Private Function ReadPlain(expected As Integer) As Byte()
            Dim h(3) As Byte
            _stream.ReadExactly(h, 0, 4)
            If Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(h) <> expected Then Throw New ProtocolException("version")
            Dim d(expected - 1) As Byte
            _stream.ReadExactly(d, 0, expected)
            Return d
        End Function

        Private Shared Function Nonce(counter As ULong) As Byte()
            Dim n(11) As Byte
            Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(n.AsSpan(4), counter)
            Return n
        End Function

        Public Structure Frame
            Public Type As Byte
            Public Data As Byte()
            Public Offset As Integer
            Public Length As Integer
        End Structure

        ''' <summary>The returned data is valid until the next call. Only one thread reads.</summary>
        Public Function ReadFrame() As Frame
            Dim h(3) As Byte
            _stream.ReadExactly(h, 0, 4)
            Dim len As Integer = Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(h)
            If len < 17 OrElse len > MaxFrame Then Throw New IOException("frame")
            If _inBuf.Length < len Then ReDim _inBuf(len - 1)
            If _plain.Length < len Then ReDim _plain(len - 1)
            _stream.ReadExactly(_inBuf, 0, len)
            Dim n As Byte() = Nonce(_recvNo)
            _recvNo += 1UL
            Try
                _recv.Decrypt(n, _inBuf.AsSpan(0, len - 16), _inBuf.AsSpan(len - 16, 16), _plain.AsSpan(0, len - 16), h)
            Catch ex As CryptographicException
                Throw New IOException("tampered", ex)       ' damaged on the way, or by someone: this connection is over
            End Try
            Return New Frame With {.Type = _plain(0), .Data = _plain, .Offset = 1, .Length = len - 17}
        End Function

        Public Sub WriteFrame(type As Byte, data As Byte(), offset As Integer, count As Integer)
            SyncLock _writeGate
                Dim len As Integer = count + 17
                If len > MaxFrame Then Throw New IOException("frame")
                If _outBuf.Length < len + 4 Then ReDim _outBuf(len + 3)
                Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(_outBuf, len)
                _outBuf(4) = type
                Buffer.BlockCopy(data, offset, _outBuf, 5, count)
                Dim n As Byte() = Nonce(_sendNo)
                _sendNo += 1UL
                _send.Encrypt(n, _outBuf.AsSpan(4, count + 1), _outBuf.AsSpan(4, count + 1), _outBuf.AsSpan(count + 5, 16), _outBuf.AsSpan(0, 4))
                _stream.Write(_outBuf, 0, len + 4)
            End SyncLock
        End Sub

        Public Sub Send(msg As JsonObject)
            Dim b As Byte() = Encoding.UTF8.GetBytes(msg.ToJsonString())
            WriteFrame(TypeJson, b, 0, b.Length)
        End Sub

        Public Sub Say(type As String)
            Send(J.Msg(type))
        End Sub

        Public Shared Function Parse(f As Frame) As JsonObject
            If f.Type <> TypeJson Then Throw New ProtocolException("order")
            Try
                Dim o = TryCast(JsonNode.Parse(Encoding.UTF8.GetString(f.Data, f.Offset, f.Length)), JsonObject)
                If o Is Nothing Then Throw New ProtocolException("json")
                Return o
            Catch ex As Exception When Not TypeOf ex Is ProtocolException
                Throw New ProtocolException("json")
            End Try
        End Function

        ''' <summary>Next message that is not a sign of life.</summary>
        Public Function Read() As JsonObject
            While True
                Dim o As JsonObject = Parse(ReadFrame())
                If J.Str(o, "t") <> "wait" Then Return o
            End While
            Return Nothing
        End Function

        Public Sub Dispose() Implements IDisposable.Dispose
            If Interlocked.Exchange(_closed, 1) <> 0 Then Return
            Try
                _client.Close()
            Catch
            End Try
        End Sub

        ''' <summary>Lets the last message out before closing.</summary>
        Public Sub Finish()
            Try
                _client.Client.Shutdown(SocketShutdown.Send)
                _client.ReceiveTimeout = 1500
                Dim b(1023) As Byte
                Dim until As Long = Environment.TickCount64 + 1500
                While Environment.TickCount64 < until AndAlso _stream.Read(b, 0, b.Length) > 0
                End While
            Catch
            End Try
            Dispose()
        End Sub
    End Class

    ''' <summary>Careful reading of messages: a missing or wrong field gives the default value.</summary>
    Public Module J
        Public Function Msg(type As String) As JsonObject
            Dim o As New JsonObject()
            o("t") = type
            Return o
        End Function

        Private Function Value(o As JsonObject, name As String) As JsonValue
            Try
                Return TryCast(o?(name), JsonValue)
            Catch ex As ArgumentException       ' the same name twice
                Throw New ProtocolException("json")
            End Try
        End Function

        Public Function Str(o As JsonObject, name As String, Optional def As String = "") As String
            Dim v As JsonValue = Value(o, name)
            Dim s As String = Nothing
            Return If(v IsNot Nothing AndAlso v.TryGetValue(s) AndAlso s IsNot Nothing, s, def)
        End Function

        Public Function Num(o As JsonObject, name As String, Optional def As Long = 0) As Long
            Dim v As JsonValue = Value(o, name)
            Dim n As Long
            Return If(v IsNot Nothing AndAlso v.TryGetValue(n), n, def)
        End Function

        Public Function Bool(o As JsonObject, name As String) As Boolean
            Dim v As JsonValue = Value(o, name)
            Dim b As Boolean
            Return v IsNot Nothing AndAlso v.TryGetValue(b) AndAlso b
        End Function

        Public Function Arr(o As JsonObject, name As String) As JsonArray
            Try
                Return If(TryCast(o?(name), JsonArray), New JsonArray())
            Catch ex As ArgumentException
                Throw New ProtocolException("json")
            End Try
        End Function
    End Module

End Namespace
