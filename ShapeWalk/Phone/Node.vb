Option Strict On
Imports System.Collections.Concurrent
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json.Nodes
Imports System.Threading

Namespace Phone

    ''' <summary>A device nearby that is also showing "Add device".</summary>
    Public Class Nearby
        Public Id As String = ""         ' first 32 characters
        Public Name As String = ""
        Public Kind As String = ""
        Public Ip As String = ""
        Public Port As Integer
        Public Seen As Long
    End Class

    ''' <summary>Questions that only the user can answer. Both may block; stop is set when the other side gives up.</summary>
    Public Interface IQuestions
        ''' <summary>Is the same code on both screens?</summary>
        Function SameCode(name As String, code As String, [stop] As CancellationToken) As Boolean
        Function Receive(name As String, title As String, files As Integer, bytes As Long, [stop] As CancellationToken) As Boolean
    End Interface

    ''' <summary>Finds the user's other devices on the network, connects with them, sends and receives.</summary>
    Public Class Node
        Implements IDisposable

        Public Const DefaultPort As Integer = 45830
        Private Const Alive As Integer = 25000
        Private Const RetryFor As Integer = 120000

        Public ReadOnly Property Me_ As Identity
        Public ReadOnly Property Settings As AppSettings
        Public ReadOnly Property Port As Integer
        Public ReadOnly Property Kind As String
        Private ReadOnly _questions As IQuestions
        Private ReadOnly _udpPort As Integer
        Private _listener As TcpListener
        Private _udp As UdpClient
        Private _over As Boolean
        Private _strangers As Integer
        Private ReadOnly _strangersByIp As New ConcurrentDictionary(Of String, Integer)

        Private Class Hint
            Public Ip As String
            Public Port As Integer
            Public Seen As Long
        End Class
        Private ReadOnly _hints As New ConcurrentDictionary(Of String, Hint)
        Private ReadOnly _nearby As New ConcurrentDictionary(Of String, Nearby)
        Private ReadOnly _calls As New ConcurrentDictionary(Of String, BlockingCollection(Of SecureChannel))
        Private ReadOnly _called As New ConcurrentDictionary(Of String, Long)
        ''' <summary>Finished transfers (number of failed files) or -1 = cancelled or failed: a late reconnection must not start them again.</summary>
        Private ReadOnly _ended As New ConcurrentDictionary(Of String, (Failed As Integer, At As Long))
        Private ReadOnly _jobs As New ConcurrentDictionary(Of String, ReceiveJob)

        Private _visibleUntil As Long
        Private _token As Byte()
        Private _asking As Integer
        ''' <summary>True while a window with the devices is open: looks for them more often.</summary>
        Public Property Watching As Boolean

        Public Event PeersChanged()
        Public Event NearbyChanged()
        ''' <summary>The QR code was used up by an attempt that failed: a new one is needed.</summary>
        Public Event QrSpent()
        Public Event Paired(p As Peer)
        Public Event TransferAdded(t As Transfer)

        Public Sub New(identity As Identity, settings As AppSettings, questions As IQuestions, Optional kind As String = "windows", Optional udpPort As Integer = DefaultPort)
            Me_ = identity
            Me.Settings = settings
            _questions = questions
            Me.Kind = kind
            _udpPort = udpPort
        End Sub

        Private Shared Sub Run(name As String, a As Action)
            Dim t As New Thread(Sub()
                                    Try
                                        a()
                                    Catch ex As Exception
                                        Log.Write(name & " ended", ex)
                                    End Try
                                End Sub) With {.IsBackground = True, .Name = name}
            t.Start()
        End Sub

        Public Sub Start()
            For Each p In {_udpPort, 0}
                Try
                    _listener = New TcpListener(IPAddress.Any, p)
                    _listener.Start(16)
                    Exit For
                Catch ex As SocketException When p <> 0
                    Log.Write("Port " & p & " is taken, using another one", ex)
                End Try
            Next
            _Port = DirectCast(_listener.LocalEndpoint, IPEndPoint).Port
            Try
                _udp = New UdpClient(AddressFamily.InterNetwork)
                _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, Lan.AllowLoopback)
                If OperatingSystem.IsWindows() Then _udp.Client.IOControl(-1744830452, {0, 0, 0, 0}, Nothing)     ' SIO_UDP_CONNRESET: an unreachable device must not break the socket
                _udp.EnableBroadcast = True
                _udp.Client.Bind(New IPEndPoint(IPAddress.Any, _udpPort))
                Run("discovery", AddressOf Listen)
            Catch ex As SocketException
                Log.Write("Discovery is not available", ex)
                _udp = Nothing
            End Try
            Run("accept", AddressOf Accept)
            Run("beat", AddressOf Beat)
            Log.Write("Ready on port " & Port)
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            _over = True
            Try
                _listener?.Stop()
                _udp?.Close()
            Catch
            End Try
            For Each j_ In _jobs.Values
                j_.Drop()
            Next
        End Sub

#Region "Finding each other"

        ''' <summary>While on, devices nearby can see this one and ask to connect. Turns itself off after five minutes.</summary>
        Public Property Visible As Boolean
            Get
                Return Environment.TickCount64 < Volatile.Read(_visibleUntil)
            End Get
            Set(value As Boolean)
                Volatile.Write(_visibleUntil, If(value, Environment.TickCount64 + 300000, 0))
                If Not value Then
                    _token = Nothing
                    _nearby.Clear()
                Else
                    Ask()
                End If
            End Set
        End Property

        ''' <summary>Text for the QR code. A new secret every time; it works once, and only while Add device is open.</summary>
        Public Function NewQr() As String
            Dim t As Byte() = RandomNumberGenerator.GetBytes(16)
            _token = t
            Dim o As New JsonObject()
            o("i") = Me_.Id
            o("k") = Convert.ToBase64String(t)
            o("p") = Port
            o("n") = Settings.Name
            o("a") = New JsonArray(Lan.Nets().Select(Function(n) CType(JsonValue.Create(n.Ip.ToString()), JsonNode)).Distinct().Take(6).ToArray())
            Return "SHAPEWALK1:" & Convert.ToBase64String(Encoding.UTF8.GetBytes(o.ToJsonString())).TrimEnd("="c).Replace("+"c, "-"c).Replace("/"c, "_"c)
        End Function

        Public Function NearbyList() As List(Of Nearby)
            Dim now As Long = Environment.TickCount64
            Return _nearby.Values.Where(Function(n) now - n.Seen < 12000).OrderBy(Function(n) n.Name).ToList()
        End Function

        Public Function IsOnline(p As Peer) As Boolean
            Dim h As Hint = Nothing
            Return _hints.TryGetValue(p.Id, h) AndAlso Environment.TickCount64 - h.Seen < Alive
        End Function

        Private Function Packet(type As String) As Byte()
            Dim o As New JsonObject()
            o("sw") = 1
            o("t") = type
            o("i") = Me_.Id.Substring(0, 32)
            o("p") = Port
            If Visible Then
                o("n") = Settings.Name
                o("k") = Kind
            End If
            ' "please connect to me": for when a firewall here stops connections from outside
            Dim c As JsonNode() = _calls.Keys.Take(8).Select(Function(x) CType(JsonValue.Create(x.Substring(0, 32)), JsonNode)).ToArray()
            If c.Length > 0 Then o("c") = New JsonArray(c)
            Return Encoding.UTF8.GetBytes(o.ToJsonString())
        End Function

        ''' <summary>Asks the network who is there, and the last known addresses directly.</summary>
        Public Sub Ask()
            If _udp Is Nothing OrElse _over Then Return
            Dim data As Byte() = Packet("q")
            Dim targets As New HashSet(Of String)
            For Each n In Lan.Nets()
                targets.Add(n.Broadcast.ToString())
                If n.Gateway IsNot Nothing AndAlso Lan.IsLocal(n.Gateway) Then targets.Add(n.Gateway.ToString())     ' the phone itself, when the PC is on its hotspot
            Next
            For Each p In Settings.PeerList()
                If p.Ip <> "" Then targets.Add(p.Ip)
            Next
            For Each target As String In targets
                Try
                    _udp.Send(data, data.Length, New IPEndPoint(IPAddress.Parse(target), _udpPort))
                Catch ex As Exception When TypeOf ex Is SocketException OrElse TypeOf ex Is ObjectDisposedException
                End Try
            Next
        End Sub

        Private Sub Beat()
            Dim online As String = ""
            While Not _over
                If Settings.PeerList().Count > 0 OrElse Visible Then Ask()
                Thread.Sleep(If(Watching OrElse Visible, 3000, 10000))
                Dim now_ As String = String.Join(",", Settings.PeerList().Where(AddressOf IsOnline).Select(Function(p) p.Id))
                If now_ <> online Then
                    online = now_
                    RaiseEvent PeersChanged()
                End If
            End While
        End Sub

        Private Sub Listen()
            While Not _over
                Try
                    Dim from As New IPEndPoint(IPAddress.Any, 0)
                    Dim d As Byte() = _udp.Receive(from)
                    If d.Length <= 2000 AndAlso Lan.IsLocal(from.Address) Then Heard(d, from)
                Catch ex As SocketException
                    If _over Then Return
                    Thread.Sleep(200)
                Catch ex As ObjectDisposedException
                    Return
                Catch ex As Exception       ' a broken packet
                End Try
            End While
        End Sub

        ''' <summary>Nothing in these packets is trusted: they only say where to try. The connection then proves who is there.</summary>
        Private Sub Heard(d As Byte(), from As IPEndPoint)
            Dim o = TryCast(JsonNode.Parse(d), JsonObject)
            If J.Num(o, "sw") <> 1 Then Return
            Dim id As String = J.Str(o, "i")
            Dim port_ As Integer = CInt(Math.Clamp(J.Num(o, "p"), 0, 65535))
            If id.Length <> 32 OrElse port_ = 0 OrElse id = Me_.Id.Substring(0, 32) Then Return
            Dim p As Peer = Settings.PeerList().Find(Function(x) x.Id.StartsWith(id, StringComparison.Ordinal))
            If p Is Nothing AndAlso Not Visible Then Return          ' strangers learn nothing, not even that this PC has ShapeWalk
            If J.Str(o, "t") = "q" Then
                Dim r As Byte() = Packet("r")
                _udp.Send(r, r.Length, from)
            End If
            Dim ip As String = from.Address.ToString()
            If p IsNot Nothing Then
                Dim was As Boolean = IsOnline(p)
                _hints(p.Id) = New Hint With {.Ip = ip, .Port = port_, .Seen = Environment.TickCount64}
                If Not was Then RaiseEvent PeersChanged()
                If J.Arr(o, "c").Any(Function(x) x IsNot Nothing AndAlso x.GetValueKind() = System.Text.Json.JsonValueKind.String AndAlso x.GetValue(Of String)() = Me_.Id.Substring(0, 32)) Then CallBack(p, ip, port_)
            End If
            If Visible AndAlso J.Str(o, "n") <> "" AndAlso p Is Nothing Then
                If _nearby.Count >= 30 AndAlso Not _nearby.ContainsKey(id) Then Return
                _nearby(id) = New Nearby With {.Id = id, .Name = Names.DeviceName(J.Str(o, "n")), .Kind = J.Str(o, "k"), .Ip = ip, .Port = port_, .Seen = Environment.TickCount64}
                RaiseEvent NearbyChanged()
            End If
        End Sub

        Private Sub CallBack(p As Peer, ip As String, port_ As Integer)
            Dim last As Long = 0
            If _called.TryGetValue(p.Id, last) AndAlso Environment.TickCount64 - last < 3000 Then Return
            _called(p.Id) = Environment.TickCount64
            Run("callback", Sub()
                                Dim ch As SecureChannel = Dial(ip, port_, p.Id, "pull")
                                Serve(ch, p)
                            End Sub)
        End Sub

#End Region

#Region "Connections"

        Private Function Hello(want As String) As JsonObject
            Dim o As JsonObject = J.Msg("hello")
            o("n") = Settings.Name
            o("k") = Kind
            o("p") = Port
            If want <> "" Then o("w") = want
            Return o
        End Function

        ''' <summary>Connects, proves both identities and says what this is about. Throws when it can't.</summary>
        Private Function Dial(ip As String, port_ As Integer, expectedId As String, want As String, Optional token As String = "", Optional expectedShort As String = Nothing) As SecureChannel
            If Not Lan.IsLocal(ip) Then Throw New ProtocolException("offline")
            Dim c As New TcpClient(AddressFamily.InterNetwork)
            Try
                If Not c.ConnectAsync(IPAddress.Parse(ip), port_).Wait(2000) Then Throw New IOException("timeout")
            Catch ex As AggregateException
                c.Dispose()
                Throw New IOException("connect", ex.InnerException)
            Catch
                c.Dispose()
                Throw
            End Try
            Dim ch As SecureChannel = SecureChannel.Open(c, True, Me_, expectedId)
            Try
                If expectedShort IsNot Nothing AndAlso Not ch.PeerId.StartsWith(expectedShort, StringComparison.Ordinal) Then Throw New ProtocolException("identity")
                Dim h As JsonObject = Hello(want)
                If token <> "" Then h("token") = token
                ch.Send(h)
                Dim r As JsonObject = ch.Read()
                If J.Str(r, "t") = "no" Then Throw New ProtocolException(J.Str(r, "why", "refused"))
                If J.Str(r, "t") <> "hello" Then Throw New ProtocolException("order")
                Seen(ch, r)
                Return ch
            Catch
                ch.Dispose()
                Throw
            End Try
        End Function

        ''' <summary>Remembers name and address of a device that has proved who it is.</summary>
        Private Sub Seen(ch As SecureChannel, h As JsonObject)
            Dim p As Peer = Settings.FindPeer(ch.PeerId)
            If p Is Nothing Then Return
            Dim n As String = Names.DeviceName(J.Str(h, "n")), port_ As Integer = CInt(Math.Clamp(J.Num(h, "p"), 0, 65535))
            _hints(p.Id) = New Hint With {.Ip = ch.RemoteIp, .Port = port_, .Seen = Environment.TickCount64}
            If p.Name <> n OrElse p.Ip <> ch.RemoteIp OrElse p.Port <> port_ Then
                p.Name = n
                p.Ip = ch.RemoteIp
                p.Port = port_
                Settings.Save()
                RaiseEvent PeersChanged()
            End If
        End Sub

        Private Sub Accept()
            While Not _over
                Dim c As TcpClient
                Try
                    c = _listener.AcceptTcpClient()
                Catch ex As Exception When TypeOf ex Is SocketException OrElse TypeOf ex Is ObjectDisposedException OrElse TypeOf ex Is InvalidOperationException
                    If _over Then Return
                    Thread.Sleep(200)
                    Continue While
                End Try
                Dim ip As IPAddress = DirectCast(c.Client.RemoteEndPoint, IPEndPoint).Address, key As String = ip.ToString()
                ' not more than 24 unknown connections at once, 6 from one address
                If Not Lan.IsLocal(ip) OrElse Volatile.Read(_strangers) >= 24 Then
                    c.Dispose()
                    Continue While
                End If
                If _strangersByIp.AddOrUpdate(key, 1, Function(k, v) v + 1) > 6 Then
                    Leave(key)
                    c.Dispose()
                    Continue While
                End If
                Interlocked.Increment(_strangers)
                Run("incoming", Sub() Welcome(c, key))
            End While
        End Sub

        Private Sub Leave(key As String)
            If _strangersByIp.AddOrUpdate(key, 0, Function(k, v) v - 1) <= 0 Then _strangersByIp.TryRemove(New KeyValuePair(Of String, Integer)(key, 0))
        End Sub

        Private Sub Welcome(c As TcpClient, key As String)
            Dim ch As SecureChannel = Nothing
            Dim known As Boolean = False
            Try
                Dim h As JsonObject
                Dim p As Peer
                Try
                    ch = SecureChannel.Open(c, False, Me_, Nothing)
                    p = Settings.FindPeer(ch.PeerId)
                    h = ch.Read()
                Finally
                    If ch Is Nothing Then c.Dispose()
                    Interlocked.Decrement(_strangers)
                    Leave(key)
                End Try
                If J.Str(h, "t") <> "hello" Then Throw New ProtocolException("order")
                Dim want As String = J.Str(h, "w")
                If want = "pair" Then
                    AnswerPairing(ch, h)
                    Return
                End If
                If p Is Nothing Then
                    Refuse(ch, "unpaired")
                    Return
                End If
                Seen(ch, h)
                known = True
                If want = "pull" Then
                    Dim q As BlockingCollection(Of SecureChannel) = Nothing
                    If Not _calls.TryGetValue(p.Id, q) Then
                        Refuse(ch, "nothing")
                        Return
                    End If
                    ch.Send(Hello(""))
                    If q.TryAdd(ch) Then ch = Nothing       ' the waiting transfer has it now
                    Return
                End If
                ch.Send(Hello(""))
                Dim mine As SecureChannel = ch
                ch = Nothing
                Serve(mine, p)
            Catch ex As ProtocolException
                Log.Write("A connection was refused: " & ex.Code & If(known, "", " (unknown device)"))
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ObjectDisposedException OrElse TypeOf ex Is SocketException
            Finally
                ch?.Dispose()
            End Try
        End Sub

        Private Shared Sub Refuse(ch As SecureChannel, why As String)
            Dim o As JsonObject = J.Msg("no")
            o("why") = why
            ch.Send(o)
            ch.Finish()
        End Sub

#End Region

#Region "Pairing"

        Private Sub AnswerPairing(ch As SecureChannel, h As JsonObject)
            Dim name As String = Names.DeviceName(J.Str(h, "n")), token As String = J.Str(h, "token")
            If token <> "" Then
                Dim good As Byte() = Interlocked.Exchange(_token, Nothing)         ' one try per code
                Dim given(15) As Byte, n As Integer
                Dim ok As Boolean = Visible AndAlso good IsNot Nothing AndAlso Convert.TryFromBase64String(token, given, n) AndAlso n = 16 AndAlso CryptographicOperations.FixedTimeEquals(given, good)
                If Not ok Then
                    Refuse(ch, "token")
                    RaiseEvent QrSpent()
                    Return
                End If
                ch.Send(Hello(""))
                AddPeer(ch, h)
                ch.Finish()
                Return
            End If
            If Not Visible Then
                Refuse(ch, "closed")
                Return
            End If
            If Interlocked.CompareExchange(_asking, 1, 0) <> 0 Then
                Refuse(ch, "busy")
                Return
            End If
            Try
                ch.Send(Hello(""))
                If Compare(ch, name) Then AddPeer(ch, h)
            Finally
                Volatile.Write(_asking, 0)
            End Try
        End Sub

        ''' <summary>Both users look at the code. True only if both say it is the same.</summary>
        Private Function Compare(ch As SecureChannel, name As String) As Boolean
            Using gone As New CancellationTokenSource()
                Dim mine As Boolean = False, theirs As Boolean = False
                Dim reader As New Thread(Sub()
                                             Try
                                                 If J.Str(ch.Read(), "t") = "yes" Then theirs = True Else gone.Cancel()
                                             Catch ex As Exception
                                                 Try
                                                     gone.Cancel()
                                                 Catch ex2 As ObjectDisposedException
                                                 End Try
                                             End Try
                                         End Sub) With {.IsBackground = True}
                Dim life As New Timer(Sub() Quietly(Sub() ch.Say("wait")), Nothing, 3000, 3000)
                reader.Start()
                Try
                    gone.CancelAfter(120000)
                    mine = _questions.SameCode(name, ch.Code, gone.Token) AndAlso Not gone.IsCancellationRequested
                    ch.Say(If(mine, "yes", "no"))
                    If mine Then reader.Join(120000)
                    Return mine AndAlso theirs AndAlso Not gone.IsCancellationRequested
                Finally
                    life.Dispose()
                    ch.Finish()
                    reader.Join(3000)
                End Try
            End Using
        End Function

        Private Shared Sub Quietly(a As Action)
            Try
                a()
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ObjectDisposedException OrElse TypeOf ex Is SocketException OrElse TypeOf ex Is InvalidOperationException
            End Try
        End Sub

        ''' <summary>Not on the caller's thread: that is the window.</summary>
        Private Shared Sub TellCancel(ch As SecureChannel)
            Run("cancel", Sub()
                              Quietly(Sub() ch.Say("cancel"))
                              ch.Finish()
                          End Sub)
        End Sub

        Private Sub AddPeer(ch As SecureChannel, h As JsonObject)
            Dim p As Peer = Settings.FindPeer(ch.PeerId)
            If p Is Nothing Then
                p = New Peer With {.Id = ch.PeerId}
                SyncLock Settings.Peers
                    Settings.Peers.Add(p)
                End SyncLock
            End If
            p.Kind = If(J.Str(h, "k") = "android", "android", "windows")
            Seen(ch, h)
            Settings.Save()
            Log.Write("Connected with a new device")
            Dim gone As Nearby = Nothing
            _nearby.TryRemove(p.Id.Substring(0, 32), gone)
            RaiseEvent Paired(p)
            RaiseEvent PeersChanged()
        End Sub

        ''' <summary>Asks a device from the nearby list. Both screens then show the same code. Throws ProtocolException with the reason.</summary>
        Public Sub PairWith(n As Nearby)
            If Interlocked.CompareExchange(_asking, 1, 0) <> 0 Then Throw New ProtocolException("busy")
            Try
                Dim ch As SecureChannel
                Try
                    ch = Dial(n.Ip, n.Port, Nothing, "pair", expectedShort:=n.Id)
                Catch ex As IOException
                    Throw New ProtocolException("offline")
                End Try
                Dim h As New JsonObject()
                h("n") = n.Name
                h("k") = n.Kind
                h("p") = n.Port
                If Not Compare(ch, n.Name) Then Throw New ProtocolException("refused")
                AddPeer(ch, h)
            Finally
                Volatile.Write(_asking, 0)
            End Try
        End Sub

        ''' <summary>Uses the text of the other device's QR code.</summary>
        Public Sub PairWithQr(text_ As String)
            If Not text_.StartsWith("SHAPEWALK1:", StringComparison.Ordinal) OrElse text_.Length > 3000 Then Throw New ProtocolException("token")
            Dim o As JsonObject
            Try
                Dim b As String = text_.Substring(10).Replace("-"c, "+"c).Replace("_"c, "/"c)
                o = TryCast(JsonNode.Parse(Convert.FromBase64String(b.PadRight(((b.Length + 3) \ 4) * 4, "="c))), JsonObject)
            Catch ex As Exception
                Throw New ProtocolException("token")
            End Try
            Dim id As String = J.Str(o, "i"), port_ As Integer = CInt(Math.Clamp(J.Num(o, "p"), 0, 65535))
            If id.Length <> 64 OrElse port_ = 0 Then Throw New ProtocolException("token")
            For Each a In J.Arr(o, "a").Take(6)
                Dim ch As SecureChannel
                Try
                    ch = Dial(a.ToString(), port_, id, "pair", J.Str(o, "k"))
                Catch ex As IOException
                    Continue For
                Catch ex As ProtocolException When ex.Code = "offline" OrElse ex.Code = "identity"
                    Continue For
                End Try
                Dim h As New JsonObject()
                h("n") = Names.DeviceName(J.Str(o, "n"))
                h("k") = "windows"
                h("p") = port_
                AddPeer(ch, h)
                ch.Finish()
                Return
            Next
            Throw New ProtocolException("offline")
        End Sub

        Public Sub Forget(p As Peer)
            SyncLock Settings.Peers
                Settings.Peers.Remove(p)
            End SyncLock
            Dim h As Hint = Nothing
            _hints.TryRemove(p.Id, h)
            For Each r In _jobs.Values.Where(Function(x) x.View.Peer.Id = p.Id)
                r.View.Cancel()
            Next
            Settings.Save()
            RaiseEvent PeersChanged()
        End Sub

#End Region

#Region "Sending"

        Public Function Send(p As Peer, paths As IEnumerable(Of String)) As Transfer
            Dim t As New Transfer(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(), True, p)
            Dim list As List(Of String) = paths.ToList()
            t.Title = If(list.Count > 0, Path.GetFileName(list(0).TrimEnd("\"c, "/"c)), "")
            RaiseEvent TransferAdded(t)
            Run("send", Sub()
                            Try
                                Dim items As List(Of Item) = ItemList.FromPaths(list)
                                If items.Count = 0 Then Throw New ProtocolException("nofiles")
                                t.Title = ItemList.Title(items)
                                t.Files = items.Where(Function(i) Not i.IsFolder).Count()
                                t.Total = items.Sum(Function(i) i.Size)
                                SendAll(t, p, items)
                            Catch ex As ProtocolException
                                t.SetState(If(ex.Code = "cancel", TransferState.Cancelled, TransferState.Failed), ex.Code)
                            Catch ex As OperationCanceledException
                                t.SetState(TransferState.Cancelled, "cancel")
                            Catch ex As Exception
                                Log.Write("Sending failed", ex)
                                t.SetState(TransferState.Failed, "error")
                            End Try
                        End Sub)
            Return t
        End Function

        Private Sub SendAll(t As Transfer, p As Peer, items As List(Of Item))
            Dim began As Boolean = False
            Dim giveUp As Long = Environment.TickCount64 + 15000
            While True
                t.Stopper.Token.ThrowIfCancellationRequested()
                Dim ch As SecureChannel = Nothing
                Dim before As Long = t.Done
                Try
                    ch = Reach(p, giveUp, t.Stopper.Token)
                    If ch Is Nothing Then Throw New ProtocolException(If(began, "lost", "offline"))
                    Using t.Stopper.Token.Register(Sub() TellCancel(ch))
                        SendOver(t, ch, items, Sub() began = True)
                    End Using
                    ch.Finish()
                    Return
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ObjectDisposedException OrElse TypeOf ex Is SocketException
                    ch?.Dispose()
                    t.Stopper.Token.ThrowIfCancellationRequested()
                    If Not began Then
                        If Environment.TickCount64 > giveUp Then Throw New ProtocolException("offline")
                    Else
                        If t.State <> TransferState.Reconnecting OrElse t.Done > before Then giveUp = Environment.TickCount64 + RetryFor
                        t.SetState(TransferState.Reconnecting)
                    End If
                    t.Stopper.Token.WaitHandle.WaitOne(700)
                Catch ex As OperationCanceledException
                    Throw           ' TellCancel closes the connection, after the other side has heard
                Catch
                    ch?.Dispose()
                    Throw
                End Try
            End While
        End Sub

        ''' <summary>Tries every address where the device may be. If nothing can get through, asks it to connect to this PC instead.</summary>
        Private Function Reach(p As Peer, until As Long, [stop] As CancellationToken) As SecureChannel
            Dim box As New BlockingCollection(Of SecureChannel)(1)
            Dim mine As Boolean = _calls.TryAdd(p.Id, box)
            Dim problem As ProtocolException = Nothing
            Try
                Dim round As Integer = 0
                Do
                    [stop].ThrowIfCancellationRequested()
                    Dim targets As New List(Of (Ip As String, Port As Integer))
                    Dim h As Hint = Nothing
                    If _hints.TryGetValue(p.Id, h) Then targets.Add((h.Ip, h.Port))
                    If p.Ip <> "" AndAlso p.Port > 0 Then targets.Add((p.Ip, p.Port))
                    For Each n In Lan.Nets()
                        If n.Gateway IsNot Nothing AndAlso p.Kind = "android" AndAlso round > 0 Then targets.Add((n.Gateway.ToString(), DefaultPort))
                    Next
                    If round > 0 OrElse targets.Count = 0 Then Ask()
                    For Each a In targets.Distinct()
                        Try
                            Return Dial(a.Ip, a.Port, p.Id, "send")
                        Catch ex As ProtocolException When ex.Code = "identity" OrElse ex.Code = "offline" OrElse ex.Code = "version" OrElse ex.Code = "commit"
                            If ex.Code <> "offline" Then problem = ex
                        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ObjectDisposedException OrElse TypeOf ex Is SocketException
                        End Try
                        If mine AndAlso box.Count > 0 Then Exit For
                    Next
                    Dim ch As SecureChannel = Nothing
                    If mine AndAlso box.TryTake(ch, 1000, [stop]) Then Return ch
                    If Not mine Then [stop].WaitHandle.WaitOne(1000)
                    round += 1
                Loop While Environment.TickCount64 < until
                If problem IsNot Nothing Then Throw problem
                Return Nothing
            Finally
                If mine Then
                    Dim x As BlockingCollection(Of SecureChannel) = Nothing
                    _calls.TryRemove(p.Id, x)
                    box.CompleteAdding()
                    Dim late As SecureChannel = Nothing
                    While box.TryTake(late)
                        late.Dispose()
                    End While
                End If
            End Try
        End Function

        Private Sub SendOver(t As Transfer, ch As SecureChannel, items As List(Of Item), begun As Action)
            Dim o As JsonObject = J.Msg("offer")
            o("id") = t.Id
            o("count") = items.Count
            o("total") = t.Total
            ch.Send(o)
            Dim at As Integer = 0
            While at < items.Count
                Dim n As Integer = Math.Min(ItemList.PerMessage, items.Count - at)
                o = J.Msg("items")
                o("a") = ItemList.ToJson(items, at, n)
                ch.Send(o)
                at += n
            End While
            If t.State <> TransferState.Reconnecting Then t.SetState(TransferState.Asking)
            Dim r As JsonObject = ch.Read()
            If J.Str(r, "t") = "no" Then Throw New ProtocolException(If(J.Str(r, "why") = "folder", "theirfolder", J.Str(r, "why", "refused")))
            If J.Str(r, "t") <> "go" Then Throw New ProtocolException("order")
            Dim nextItem As Long = J.Num(r, "next"), offset As Long = J.Num(r, "off")
            If nextItem < 0 OrElse nextItem > items.Count OrElse offset < 0 OrElse (nextItem < items.Count AndAlso offset > items(CInt(nextItem)).Size) Then Throw New ProtocolException("order")
            begun()
            t.Restart(items.Take(CInt(nextItem)).Sum(Function(i) i.Size) + offset)
            t.SetState(TransferState.Running)

            ' the other side reports what it has written, and may stop the transfer
            Dim results As New BlockingCollection(Of JsonObject)
            Dim failure As Exception = Nothing
            Dim reader As New Thread(Sub()
                                         Try
                                             While True
                                                 Dim m As JsonObject = ch.Read()
                                                 Select Case J.Str(m, "t")
                                                     Case "at"
                                                         t.FilesDone = CInt(Math.Clamp(J.Num(m, "f"), 0, items.Count))
                                                         t.Progress(Math.Clamp(J.Num(m, "b"), 0, t.Total))
                                                     Case "result"
                                                         results.Add(m)
                                                         If J.Arr(m, "bad").Count = 0 Then Return
                                                     Case "cancel" : Throw New ProtocolException("refused")
                                                     Case "no" : Throw New ProtocolException(If(J.Str(m, "why") = "folder", "theirfolder", J.Str(m, "why", "refused")))
                                                     Case Else : Throw New ProtocolException("order")
                                                 End Select
                                             End While
                                         Catch ex As Exception
                                             failure = ex
                                             ch.Dispose()
                                         Finally
                                             results.CompleteAdding()
                                         End Try
                                     End Sub) With {.IsBackground = True}
            reader.Start()
            Dim life As New Timer(Sub() Quietly(Sub() ch.Say("wait")), Nothing, 3000, 3000)      ' also while a slow file is opened or read again
            Try
                For i As Integer = CInt(nextItem) To items.Count - 1
                    If Not items(i).IsFolder Then SendFile(t, ch, items(i), i, If(i = nextItem, offset, 0))
                Next
                Do
                    ch.Say("done")
                    Dim m As JsonObject = Nothing
                    If Not results.TryTake(m, Timeout.Infinite, t.Stopper.Token) Then Throw New IOException("closed")
                    Dim bad As JsonArray = J.Arr(m, "bad")
                    If bad.Count = 0 Then
                        t.FilesFailed = CInt(Math.Clamp(J.Num(m, "failed"), 0, items.Count))
                        t.FilesDone = t.Files - t.FilesFailed
                        t.Current = ""
                        If t.FilesFailed = 0 Then t.Done = t.Total
                        t.SetState(TransferState.Done)
                        Return
                    End If
                    For Each b In bad
                        Dim i As Long
                        If b Is Nothing OrElse Not b.AsValue().TryGetValue(i) OrElse i < 0 OrElse i >= items.Count OrElse items(CInt(i)).IsFolder Then Throw New ProtocolException("order")
                        SendFile(t, ch, items(CInt(i)), CInt(i), 0)
                    Next
                Loop
            Catch ex As Exception When failure IsNot Nothing AndAlso Not TypeOf ex Is OperationCanceledException
                If TypeOf failure Is ProtocolException Then Throw New ProtocolException(DirectCast(failure, ProtocolException).Code)
                Throw New IOException("closed", failure)
            Finally
                life.Dispose()
            End Try
        End Sub

        Private Shared Sub SendFile(t As Transfer, ch As SecureChannel, it As Item, index As Integer, offset As Long)
            t.Current = it.Path
            Dim buf(262143) As Byte
            Dim o As JsonObject
            Dim fs As FileStream = Nothing
            Try
                Try
                    fs = New FileStream(it.Source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete, 1, FileOptions.SequentialScan)
                    If fs.Length < it.Size Then Throw New IOException("The file became smaller")
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                    Log.Write("A file could not be read", ex)
                    o = J.Msg("skip")
                    o("i") = index
                    ch.Send(o)
                    Return
                End Try
                Using hash As IncrementalHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256)
                    Dim pos As Long = 0
                    o = J.Msg("file")
                    o("i") = index
                    o("off") = offset
                    ch.Send(o)
                    While pos < it.Size
                        t.Stopper.Token.ThrowIfCancellationRequested()
                        ' the part that is already there is only read again for the final check
                        Dim want As Integer = CInt(Math.Min(buf.Length, If(pos < offset, offset, it.Size) - pos))
                        Dim n As Integer
                        Try
                            n = fs.Read(buf, 0, want)
                        Catch ex As IOException
                            n = 0
                        End Try
                        If n = 0 Then
                            o = J.Msg("skip")
                            o("i") = index
                            ch.Send(o)
                            Return
                        End If
                        hash.AppendData(buf, 0, n)
                        If pos >= offset Then
                            ch.WriteFrame(SecureChannel.TypeData, buf, 0, n)
                        End If
                        pos += n
                    End While
                    o = J.Msg("end")
                    o("i") = index
                    o("sha") = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant()
                    ch.Send(o)
                End Using
            Finally
                fs?.Dispose()
            End Try
        End Sub

#End Region

#Region "Receiving"

        Private Class ReceiveJob
            Public View As Transfer
            Public Items As List(Of Item)
            Public Store As Incoming
            Public NextItem As Integer
            Public Before As Long
            Public Bad As New List(Of Integer)
            Public Retry As List(Of Integer)
            Public Round As Integer
            Public Failed As Integer
            Public Channel As SecureChannel
            Public ReadOnly Busy As New Object()
            Public LostAt As Long

            Public Sub Drop()
                Try
                    Channel?.Dispose()
                    If Monitor.TryEnter(Busy, 3000) Then
                        Try
                            Store?.Dispose()
                        Finally
                            Monitor.Exit(Busy)
                        End Try
                    End If
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                End Try
            End Sub
        End Class

        ''' <summary>The other device is connected and wants to send.</summary>
        Private Sub Serve(ch As SecureChannel, p As Peer)
            Dim job As ReceiveJob = Nothing
            Dim key As String = Nothing
            Try
                Dim o As JsonObject = ch.Read()
                If J.Str(o, "t") <> "offer" Then Throw New ProtocolException("order")
                Dim id As String = J.Str(o, "id"), count As Long = J.Num(o, "count"), total As Long = J.Num(o, "total")
                If id.Length <> 32 OrElse Not id.All(AddressOf Char.IsAsciiHexDigitLower) OrElse count < 1 OrElse count > ItemList.MaxItems Then Throw New ProtocolException("items")
                Dim items As New List(Of Item), sum As Long = 0
                While items.Count < count
                    o = ch.Read()
                    Dim a As JsonArray = J.Arr(o, "a")
                    If J.Str(o, "t") <> "items" OrElse a.Count = 0 Then Throw New ProtocolException("order")
                    ItemList.Append(items, a, sum, CInt(count))
                End While
                If sum <> total Then Throw New ProtocolException("items")
                key = p.Id & "/" & id
                Dim past As (Failed As Integer, At As Long) = Nothing
                If _ended.TryGetValue(key, past) Then
                    If past.Failed < 0 Then
                        Refuse(ch, "refused")
                    Else
                        o = J.Msg("go")
                        o("next") = items.Count
                        o("off") = 0
                        ch.Send(o)
                        If J.Str(ch.Read(), "t") = "done" Then
                            o = J.Msg("result")
                            o("failed") = past.Failed
                            ch.Send(o)
                        End If
                        ch.Finish()
                    End If
                    Return
                End If
                If _jobs.TryGetValue(key, job) Then
                    If job.Items.Count <> items.Count OrElse job.View.Total <> total Then Throw New ProtocolException("items")
                    job.Channel?.Dispose()          ' the lost connection may still look alive here
                Else
                    job = Prepare(ch, p, id, items, total)
                    If job Is Nothing Then Return
                    _jobs(key) = job
                    RaiseEvent TransferAdded(job.View)
                End If
                SyncLock job.Busy
                    If job.View.IsOver Then
                        Refuse(ch, "refused")
                        Return
                    End If
                    job.Channel = ch
                    Using job.View.Stopper.Token.Register(Sub() TellCancel(ch))
                        Using life As New Timer(Sub() Quietly(Sub() ch.Say("wait")), Nothing, 3000, 3000)
                            Take(job, ch)
                        End Using
                    End Using
                End SyncLock
                Close(key, job)
                ch.Finish()
            Catch ex As ProtocolException
                Log.Write("Receiving stopped: " & ex.Code)
                If job IsNot Nothing Then
                    job.View.SetState(If(ex.Code = "cancel" OrElse job.View.Stopper.IsCancellationRequested, TransferState.Cancelled, TransferState.Failed), ex.Code)
                    Close(key, job)
                End If
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ObjectDisposedException OrElse TypeOf ex Is SocketException OrElse TypeOf ex Is UnauthorizedAccessException
                If job Is Nothing OrElse job.Channel IsNot ch Then Return      ' a newer connection has taken over
                If job.View.Stopper.IsCancellationRequested Then
                    job.View.SetState(TransferState.Cancelled, "cancel")
                    Close(key, job)
                ElseIf Not job.View.IsOver Then
                    job.View.SetState(TransferState.Reconnecting)
                    job.LostAt = Environment.TickCount64
                    Dim mark As Long = job.LostAt
                    Dim j_ As ReceiveJob = job, k As String = key
                    Run("wait", Sub()
                                    j_.View.Stopper.Token.WaitHandle.WaitOne(RetryFor + 30000)
                                    If j_.LostAt <> mark OrElse j_.View.State <> TransferState.Reconnecting Then Return
                                    j_.View.SetState(If(j_.View.Stopper.IsCancellationRequested, TransferState.Cancelled, TransferState.Failed), If(j_.View.Stopper.IsCancellationRequested, "cancel", "lost"))
                                    Close(k, j_)
                                End Sub)
                End If
            Finally
                ch.Dispose()
            End Try
        End Sub

        Private Sub Close(key As String, job As ReceiveJob)
            For Each old In _ended.Where(Function(e) Environment.TickCount64 - e.Value.At > 1800000).ToList()
                _ended.TryRemove(old)
            Next
            _ended(key) = (If(job.View.State = TransferState.Done, job.View.FilesFailed, -1), Environment.TickCount64)
            Dim x As ReceiveJob = Nothing
            _jobs.TryRemove(key, x)
            job.Drop()
        End Sub

        Private Function Prepare(ch As SecureChannel, p As Peer, id As String, items As List(Of Item), total As Long) As ReceiveJob
            Dim v As New Transfer(id, False, p) With {.Files = items.Where(Function(i) Not i.IsFolder).Count(), .Total = total, .Title = Names.SafeName(ItemList.Title(items))}
            If _jobs.Values.Where(Function(x) x.View.Peer.Id = p.Id).Count() >= 8 Then
                Refuse(ch, "busy")
                Return Nothing
            End If
            If Settings.AskBefore Then
                Using gone As New CancellationTokenSource(120000)
                    Using life As New Timer(Sub()
                                                Try
                                                    ch.Say("wait")
                                                Catch ex As Exception
                                                    Quietly(Sub() gone.Cancel())
                                                End Try
                                            End Sub, Nothing, 2000, 2000)
                        If Not _questions.Receive(p.Name, v.Title, v.Files, total, gone.Token) Then
                            Refuse(ch, "refused")
                            Return Nothing
                        End If
                    End Using
                End Using
            End If
            Dim folder As String = If(Settings.SaveFolder = "", AppSettings.SuggestedFolder(), Settings.SaveFolder)
            Dim store As Incoming
            Try
                store = New Incoming(folder)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
                Log.Write("The folder for received files can't be used", ex)
                RaiseEvent TransferAdded(v)
                v.SetState(TransferState.Failed, "folder")
                Refuse(ch, "folder")
                Return Nothing
            End Try
            If store.FreeSpace() - 50000000 < total Then
                store.Dispose()
                Refuse(ch, "space")
                Return Nothing
            End If
            Return New ReceiveJob With {.View = v, .Items = items, .Store = store}
        End Function

        Private Sub Take(job As ReceiveJob, ch As SecureChannel)
            Dim v As Transfer = job.View, st As Incoming = job.Store
            If job.Retry IsNot Nothing Then
                ' the connection was lost while damaged files were sent again: ask for them once more after the reconnection
                job.Bad = job.Bad.Union(job.Retry).ToList()
                job.Retry = Nothing
                st.DropPart()
            End If
            Dim o As JsonObject = J.Msg("go")
            o("next") = job.NextItem
            o("off") = If(st.HasPart, st.Written, 0)
            ch.Send(o)
            v.Restart(job.Before + st.Written)
            v.SetState(TransferState.Running)
            Dim open As Integer = -1, told As Long = 0
            While True
                Dim f As SecureChannel.Frame = ch.ReadFrame()
                If f.Type = SecureChannel.TypeData Then
                    If open < 0 OrElse st.Written + f.Length > job.Items(open).Size Then Throw New ProtocolException("size")
                    Try
                        st.Write(f.Data, f.Offset, f.Length)
                    Catch ex As IOException
                        DiskProblem(ch, ex)
                    End Try
                    If job.Retry Is Nothing Then v.Progress(job.Before + st.Written)
                    Report(ch, v, told, False)
                    Continue While
                End If
                Dim m As JsonObject = SecureChannel.Parse(f)
                Dim i As Long = J.Num(m, "i", -1)
                If (J.Str(m, "t") = "file" OrElse J.Str(m, "t") = "skip") AndAlso (i < 0 OrElse i >= job.Items.Count) Then Throw New ProtocolException("order")
                Select Case J.Str(m, "t")
                    Case "wait"
                    Case "file"
                        If open >= 0 Then Throw New ProtocolException("order")
                        PassFolders(job, ch)
                        Dim off As Long = J.Num(m, "off")
                        If job.Retry IsNot Nothing Then
                            If off <> 0 OrElse Not job.Retry.Contains(CInt(Math.Clamp(i, -1, Integer.MaxValue))) Then Throw New ProtocolException("order")
                        ElseIf i <> job.NextItem Then
                            Throw New ProtocolException("order")
                        End If
                        open = CInt(i)
                        If off > 0 Then
                            If Not st.HasPart OrElse off <> st.Written Then Throw New ProtocolException("order")
                        Else
                            Try
                                st.Begin()
                            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                                DiskProblem(ch, ex)
                            End Try
                        End If
                        v.Current = String.Join("/", Names.SafeParts(job.Items(open).Path))
                    Case "end"
                        If open < 0 OrElse i <> open Then Throw New ProtocolException("order")
                        Dim ok As Boolean
                        Try
                            ok = st.Commit(job.Items(open), J.Str(m, "sha"))
                        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                            DiskProblem(ch, ex)
                        End Try
                        If ok Then v.FilesDone += 1 Else job.Bad.Add(open)
                        Advance(job, open)
                        open = -1
                        v.ResultPath = st.FirstResult
                        Report(ch, v, told, False)
                    Case "skip"
                        PassFolders(job, ch)
                        If job.Retry Is Nothing Then
                            If i <> job.NextItem Then Throw New ProtocolException("order")
                        ElseIf Not job.Retry.Contains(CInt(Math.Clamp(i, -1, Integer.MaxValue))) Then
                            Throw New ProtocolException("order")
                        End If
                        st.DropPart()
                        job.Failed += 1
                        Advance(job, CInt(i))
                        open = -1
                    Case "done"
                        PassFolders(job, ch)
                        If open >= 0 OrElse job.NextItem < job.Items.Count OrElse (job.Retry IsNot Nothing AndAlso job.Retry.Count > 0) Then Throw New ProtocolException("order")
                        Report(ch, v, told, True)
                        o = J.Msg("result")
                        If job.Bad.Count > 0 AndAlso job.Round < 2 Then
                            job.Round += 1
                            job.Retry = job.Bad
                            job.Bad = New List(Of Integer)
                            o("bad") = New JsonArray(job.Retry.Select(Function(x) CType(JsonValue.Create(x), JsonNode)).ToArray())
                            ch.Send(o)
                            Continue While
                        End If
                        v.FilesFailed = job.Failed + job.Bad.Count
                        o("failed") = v.FilesFailed
                        ch.Send(o)
                        v.Current = ""
                        v.ResultPath = st.FirstResult
                        If v.FilesFailed = 0 Then v.Done = v.Total
                        v.SetState(TransferState.Done)
                        Return
                    Case "cancel"
                        Throw New ProtocolException("cancel")
                    Case Else
                        Throw New ProtocolException("order")
                End Select
            End While
        End Sub

        Private Shared Sub DiskProblem(ch As SecureChannel, ex As Exception)
            Log.Write("Can't write received files", ex)
            Dim full As Boolean = (ex.HResult And &HFFFF) = 112 OrElse (ex.HResult And &HFFFF) = 28
            Quietly(Sub() Refuse(ch, If(full, "space", "folder")))
            Throw New ProtocolException(If(full, "space", "folder"))
        End Sub

        Private Shared Sub Advance(job As ReceiveJob, i As Integer)
            If job.Retry IsNot Nothing Then
                job.Retry.Remove(i)
            Else
                job.Before += job.Items(i).Size
                job.NextItem = i + 1
            End If
        End Sub

        Private Shared Sub PassFolders(job As ReceiveJob, ch As SecureChannel)
            While job.NextItem < job.Items.Count AndAlso job.Items(job.NextItem).IsFolder
                Try
                    job.Store.MakeFolder(job.Items(job.NextItem))
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                    DiskProblem(ch, ex)
                End Try
                job.NextItem += 1
            End While
        End Sub

        Private Shared Sub Report(ch As SecureChannel, v As Transfer, ByRef told As Long, force As Boolean)
            If Not force AndAlso Environment.TickCount64 - told < 300 Then Return
            told = Environment.TickCount64
            Dim o As JsonObject = J.Msg("at")
            o("b") = v.Done
            o("f") = v.FilesDone
            ch.Send(o)
        End Sub

#End Region

    End Class

End Namespace
