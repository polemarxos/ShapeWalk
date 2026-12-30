Option Strict On
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json.Nodes
Imports System.Threading

Namespace Phone

    Public Enum TransferState
        Connecting
        Asking
        Running
        Reconnecting
        Done
        Failed
        Cancelled
    End Enum

    ''' <summary>One file or empty folder of a transfer. Path uses / between folders.</summary>
    Public Class Item
        Public Path As String = ""
        Public Size As Long
        Public Time As Long
        Public IsFolder As Boolean
        ''' <summary>Only on the sending side.</summary>
        Public Source As String
    End Class

    ''' <summary>What the screen shows for one transfer.</summary>
    Public Class Transfer
        Public ReadOnly Property Id As String
        Public ReadOnly Property Outgoing As Boolean
        Public ReadOnly Property Peer As Peer
        Public Property State As TransferState = TransferState.Connecting
        ''' <summary>See Lang.Explain.</summary>
        Public Property [Error] As String = ""
        Public Property Files As Integer
        Public Property FilesDone As Integer
        Public Property FilesFailed As Integer
        Public Property Total As Long
        Public Property Done As Long
        Public Property Title As String = ""
        Public Property Current As String = ""
        ''' <summary>Bytes per second.</summary>
        Public Property Speed As Double
        ''' <summary>Received file or folder, for the Open button.</summary>
        Public Property ResultPath As String = ""
        Public ReadOnly Property Started As DateTime = DateTime.Now
        Public Event Changed(t As Transfer)

        Friend ReadOnly Stopper As New CancellationTokenSource()
        Private _mark As Long, _markAt As Long = Environment.TickCount64

        Public Sub New(id As String, outgoing As Boolean, peer As Peer)
            Me.Id = id
            Me.Outgoing = outgoing
            Me.Peer = peer
        End Sub

        Public ReadOnly Property IsOver As Boolean
            Get
                Return State = TransferState.Done OrElse State = TransferState.Failed OrElse State = TransferState.Cancelled
            End Get
        End Property

        Friend Sub SetState(s As TransferState, Optional err As String = "")
            If IsOver Then Return
            State = s
            [Error] = err
            If s <> TransferState.Running Then Speed = 0
            Touch()
        End Sub

        Friend Sub Progress(bytes As Long)
            Done = bytes
            Dim now As Long = Environment.TickCount64, dt As Long = now - _markAt
            If dt < 400 Then Return
            Dim s As Double = Math.Max(0, bytes - _mark) * 1000.0 / dt
            Speed = If(Speed <= 0, s, Speed * 0.6 + s * 0.4)
            _mark = bytes
            _markAt = now
            Touch()
        End Sub

        Friend Sub Restart(bytes As Long)
            _mark = bytes
            _markAt = Environment.TickCount64
            Done = bytes
        End Sub

        Friend Sub Touch()
            RaiseEvent Changed(Me)
        End Sub

        Public Sub Cancel()
            Try
                Stopper.Cancel()
            Catch ex As ObjectDisposedException
            End Try
        End Sub
    End Class

    Public Module ItemList
        Public Const MaxItems As Integer = 100000
        Public Const PerMessage As Integer = 400

        ''' <summary>Files and folders the user chose, with everything inside the folders. Links to other places are not followed.</summary>
        Public Function FromPaths(paths As IEnumerable(Of String)) As List(Of Item)
            Dim list As New List(Of Item)
            Dim used As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            For Each p In paths
                Try
                    Dim full As String = Path.GetFullPath(p)
                    Dim name As String = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                    If name = "" Then name = "Drive " & full.Substring(0, 1)
                    Dim plain As String = name, n As Integer = 2
                    While Not used.Add(name)
                        name = Path.GetFileNameWithoutExtension(plain) & " (" & n & ")" & Path.GetExtension(plain)
                        n += 1
                    End While
                    If Directory.Exists(full) Then
                        Walk(full, name, list)
                    ElseIf File.Exists(full) Then
                        AddFile(full, name, list)
                    End If
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
                    Log.Write("Can't read a chosen file", ex)
                End Try
            Next
            Return list
        End Function

        Private Sub AddFile(full As String, rel As String, list As List(Of Item))
            If list.Count >= MaxItems Then Throw New ProtocolException("toomany")
            Dim fi As New FileInfo(full)
            list.Add(New Item With {.Path = rel, .Size = fi.Length, .Time = New DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeMilliseconds(), .Source = full})
        End Sub

        Private Sub Walk(folder As String, rel As String, list As List(Of Item))
            Dim before As Integer = list.Count
            Try
                For Each f In Directory.GetFiles(folder)
                    AddFile(f, rel & "/" & Path.GetFileName(f), list)
                Next
                For Each d In Directory.GetDirectories(folder)
                    If (File.GetAttributes(d) And FileAttributes.ReparsePoint) = 0 Then Walk(d, rel & "/" & Path.GetFileName(d), list)
                Next
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                Log.Write("Can't read a folder", ex)
            End Try
            If list.Count = before Then list.Add(New Item With {.Path = rel, .IsFolder = True})
        End Sub

        Public Function Title(items As List(Of Item)) As String
            Dim tops As List(Of String) = items.Select(Function(i) i.Path.Split("/"c)(0)).Distinct().Take(2).ToList()
            Return If(tops.Count = 0, "", tops(0))
        End Function

        Public Function ToJson(items As List(Of Item), from As Integer, count As Integer) As JsonArray
            Dim a As New JsonArray()
            For i As Integer = from To from + count - 1
                Dim o As New JsonObject()
                o("p") = items(i).Path
                If items(i).IsFolder Then
                    o("d") = True
                Else
                    o("s") = items(i).Size
                    o("m") = items(i).Time
                End If
                a.Add(o)
            Next
            Return a
        End Function

        ''' <summary>Checks everything the other side claims before a single byte is written.</summary>
        Public Sub Append(items As List(Of Item), a As JsonArray, ByRef total As Long, limit As Integer)
            For Each n As JsonNode In a
                Dim o = TryCast(n, JsonObject)
                If o Is Nothing OrElse items.Count >= limit Then Throw New ProtocolException("items")
                Dim it As New Item With {.Path = J.Str(o, "p"), .Size = J.Num(o, "s"), .Time = J.Num(o, "m"), .IsFolder = J.Bool(o, "d")}
                If it.IsFolder Then it.Size = 0
                If Names.SafeParts(it.Path) Is Nothing OrElse it.Size < 0 OrElse it.Size > (1L << 50) Then Throw New ProtocolException("items")
                total += it.Size
                If total > (1L << 52) Then Throw New ProtocolException("items")
                items.Add(it)
            Next
        End Sub
    End Module

    ''' <summary>Received files on their way to the folder the user chose. One per transfer; it survives a lost connection.</summary>
    Public Class Incoming
        Implements IDisposable

        Public ReadOnly Root As String
        Private ReadOnly _temp As String
        Private ReadOnly _tops As New Dictionary(Of String, String)(StringComparer.Ordinal)
        Private _part As String
        Private _file As FileStream
        Private _hash As IncrementalHash
        Private _written As Long
        Public Property FirstResult As String = ""

        Public Const TempName As String = ".parts"

        Public Sub New(root As String)
            Me.Root = Path.GetFullPath(root)
            Directory.CreateDirectory(Me.Root)
            _temp = Path.Combine(Me.Root, TempName)
            Dim d As DirectoryInfo = Directory.CreateDirectory(_temp)
            If (d.Attributes And FileAttributes.ReparsePoint) <> 0 Then Throw New IOException("The folder for parts is a link")
            d.Attributes = d.Attributes Or FileAttributes.Hidden
        End Sub

        ''' <summary>Removes what a crash left behind.</summary>
        Public Shared Sub Sweep(root As String)
            Try
                If root = "" Then Return
                Dim t As New DirectoryInfo(Path.Combine(root, TempName))
                If t.Exists AndAlso (t.Attributes And FileAttributes.ReparsePoint) = 0 Then t.Delete(True)
            Catch ex As Exception
                Log.Write("Old parts could not be removed", ex)
            End Try
        End Sub

        Public ReadOnly Property Written As Long
            Get
                Return _written
            End Get
        End Property

        Public Function FreeSpace() As Long
            Try
                Return New DriveInfo(If(Path.GetPathRoot(Root), Root)).AvailableFreeSpace
            Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is IOException
                Return Long.MaxValue      ' a network folder doesn't tell
            End Try
        End Function

        Public Sub Begin()
            DropPart()
            _part = Path.Combine(_temp, Guid.NewGuid().ToString("N") & ".part")
            _file = New FileStream(_part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 18)
            _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256)
            _written = 0
        End Sub

        Public ReadOnly Property HasPart As Boolean
            Get
                Return _file IsNot Nothing
            End Get
        End Property

        Public Sub Write(data As Byte(), offset As Integer, count As Integer)
            _file.Write(data, offset, count)
            _hash.AppendData(data, offset, count)
            _written += count
        End Sub

        ''' <summary>Checks the file and moves it to its place. False: the content is not what was sent.</summary>
        Public Function Commit(it As Item, sha As String) As Boolean
            Dim actual As String = Convert.ToHexString(_hash.GetHashAndReset()).ToLowerInvariant()
            _file.Dispose()
            _file = Nothing
            If _written <> it.Size OrElse actual <> sha Then
                DropPart()
                Return False
            End If
            Try
                If it.Time > 0 AndAlso it.Time < DateTimeOffset.MaxValue.ToUnixTimeMilliseconds() Then File.SetLastWriteTimeUtc(_part, DateTimeOffset.FromUnixTimeMilliseconds(it.Time).UtcDateTime)
            Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is IOException
            End Try
            Dim target As String = Place(it)
            If OperatingSystem.IsWindows() AndAlso Names.CanRunCode(target) Then MarkFromElsewhere(_part)
            target = MoveUnique(_part, target)
            _part = Nothing
            Note(it, target)
            Return True
        End Function

        Public Sub MakeFolder(it As Item)
            Dim parts As String() = Names.SafeParts(it.Path)
            Dim target As String = Inside(Path.Combine({TopFolder(parts(0))}.Concat(parts.Skip(1)).ToArray()))
            Directory.CreateDirectory(target)
            Note(it, target)
        End Sub

        Private Sub Note(it As Item, target As String)
            Dim top As String = Names.SafeParts(it.Path)(0)
            Dim r As String = If(it.Path.Contains("/"c) OrElse it.IsFolder, _tops(top), target)
            If FirstResult = "" Then
                FirstResult = r
            ElseIf FirstResult <> r Then
                FirstResult = Root       ' several things: open the folder
            End If
        End Sub

        ''' <summary>Final path, always inside the chosen folder.</summary>
        Private Function Place(it As Item) As String
            Dim parts As String() = Names.SafeParts(it.Path)
            If parts.Length = 1 Then Return Inside(Path.Combine(Root, parts(0)))
            Dim target As String = Inside(Path.Combine({TopFolder(parts(0))}.Concat(parts.Skip(1)).ToArray()))
            Directory.CreateDirectory(Path.GetDirectoryName(target))
            Return target
        End Function

        Private Function Inside(p As String) As String
            Dim full As String = Path.GetFullPath(p)
            Dim start As String = If(Path.EndsInDirectorySeparator(Root), Root, Root & Path.DirectorySeparatorChar)
            If Not full.StartsWith(start, StringComparison.OrdinalIgnoreCase) Then Throw New ProtocolException("path")
            Return full
        End Function

        ''' <summary>A folder is always a new one: nothing that was already there is mixed in or replaced.</summary>
        Private Function TopFolder(name As String) As String
            Dim d As String = Nothing
            If _tops.TryGetValue(name, d) Then Return d
            Dim n As Integer = 1
            Do
                d = Inside(Path.Combine(Root, If(n = 1, name, name & " (" & n & ")")))
                n += 1
            Loop While Directory.Exists(d) OrElse File.Exists(d)
            Directory.CreateDirectory(d)
            _tops(name) = d
            Return d
        End Function

        Private Shared Function MoveUnique(source As String, target As String) As String
            Dim dir As String = Path.GetDirectoryName(target), stem As String = Path.GetFileNameWithoutExtension(target), ext As String = Path.GetExtension(target)
            Dim t As String = target
            For n As Integer = 2 To 100000
                If Not File.Exists(t) AndAlso Not Directory.Exists(t) Then
                    Try
                        File.Move(source, t, False)
                        Return t
                    Catch ex As IOException When File.Exists(t)
                        ' someone else just made a file with this name
                    End Try
                End If
                t = Path.Combine(dir, stem & " (" & n & ")" & ext)
            Next
            Throw New IOException("No free name")
        End Function

        ''' <summary>The same mark browsers leave, so Windows asks before a received program runs.</summary>
        Private Shared Sub MarkFromElsewhere(file As String)
            Try
                IO.File.WriteAllText(file & ":Zone.Identifier", "[ZoneTransfer]" & vbCrLf & "ZoneId=3" & vbCrLf, Encoding.ASCII)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is NotSupportedException OrElse TypeOf ex Is ArgumentException
                Log.Write("This drive can't hold the mark for received programs", ex)
            End Try
        End Sub

        Public Sub DropPart()
            Try
                _file?.Dispose()
                _file = Nothing
                _hash?.Dispose()
                _hash = Nothing
                If _part IsNot Nothing Then File.Delete(_part)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                Log.Write("A part could not be deleted", ex)
            End Try
            _part = Nothing
            _written = 0
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            DropPart()
            Try
                If Directory.Exists(_temp) AndAlso Not Directory.EnumerateFileSystemEntries(_temp).Any() Then Directory.Delete(_temp)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            End Try
        End Sub
    End Class

End Namespace
