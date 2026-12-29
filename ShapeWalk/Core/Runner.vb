Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks

Public Class ToolResult
    Public Property ExitCode As Integer
    ''' <summary>The last part of what the program wrote.</summary>
    Public Property Output As String
End Class

Public Class ToolFailed
    Inherits Exception
    Public ReadOnly Property Result As ToolResult
    Public Sub New(message As String, r As ToolResult)
        MyBase.New(message)
        Result = r
    End Sub
End Class

''' <summary>Finds a program inside "tools".</summary>
Public Module Tool
    Public Function Find(folder As String, name As String) As String
        Dim dir = Path.Combine(Paths.Tools, folder), file = name & If(OperatingSystem.IsWindows(), ".exe", "")
        If Directory.Exists(dir) Then
            Dim hit = Directory.EnumerateFiles(dir, file, SearchOption.AllDirectories).FirstOrDefault()
            If hit IsNot Nothing Then Return hit
        End If
        Throw New FileNotFoundException(Lang.T($"Λείπει το {file} από τον φάκελο tools\{folder}. Σβήσε αυτόν τον φάκελο για να κατέβει ξανά.", $"{file} is missing from tools\{folder}. Delete that folder and it is downloaded again."))
    End Function
End Module

''' <summary>Runs the engines: their text goes to a function, and they stop when the user cancels or ShapeWalk closes.</summary>
Public Module Runner
    Private ReadOnly Alive As New HashSet(Of Process)

    Public Async Function RunAsync(exe As String, args As IEnumerable(Of String), dir As String, onLine As Action(Of String), ct As CancellationToken, Optional mustWork As Boolean = True) As Task(Of ToolResult)
        ct.ThrowIfCancellationRequested()
        Dim info As New ProcessStartInfo(exe) With {.UseShellExecute = False, .CreateNoWindow = True, .WorkingDirectory = dir,
            .RedirectStandardOutput = True, .RedirectStandardError = True, .RedirectStandardInput = True, .StandardOutputEncoding = Encoding.UTF8, .StandardErrorEncoding = Encoding.UTF8}
        For Each a In args : info.ArgumentList.Add(a) : Next
        ' the engines keep their own settings and caches in the user's profile: here everything stays in "tools"
        Dim own = Path.Combine(Paths.Tools, "data")
        Directory.CreateDirectory(own)
        If OperatingSystem.IsWindows() Then
            For Each v In {"APPDATA", "LOCALAPPDATA"} : info.Environment(v) = own : Next
        End If
        Dim shown = Path.GetFileName(exe) & " " & String.Join(" ", args.Select(Function(a) If(a.Contains(" "c), """" & a & """", a)))
        Log.Write(shown)
        Dim tail As New Queue(Of String), clock = Stopwatch.StartNew()
        Dim take = Sub(line As String)
                       If String.IsNullOrWhiteSpace(line) Then Return
                       SyncLock tail
                           tail.Enqueue(line)
                           If tail.Count > 400 Then tail.Dequeue()
                       End SyncLock
                       onLine?.Invoke(line)
                   End Sub
        Using p As New Process With {.StartInfo = info}
            p.Start()
            SyncLock Alive : Alive.Add(p) : End SyncLock
            Try
                p.StandardInput.Close()
                Using ct.Register(Sub() Kill(p))
                    Await Task.WhenAll(ReadAsync(p.StandardOutput, take), ReadAsync(p.StandardError, take)).ConfigureAwait(False)
                    Await p.WaitForExitAsync().ConfigureAwait(False)
                End Using
            Finally
                SyncLock Alive : Alive.Remove(p) : End SyncLock
            End Try
            ct.ThrowIfCancellationRequested()
            Dim r As New ToolResult With {.ExitCode = p.ExitCode, .Output = String.Join(vbLf, tail)}
            Log.Write($"{Path.GetFileName(exe)} ended with {p.ExitCode} after {Fmt.Time(clock.Elapsed.TotalSeconds)}")
            If p.ExitCode <> 0 AndAlso mustWork Then
                Log.Write("Its last lines:" & vbLf & String.Join(vbLf, tail.TakeLast(60)))
                Throw New ToolFailed(Path.GetFileNameWithoutExtension(exe) & ": " & String.Join(vbLf, tail.TakeLast(6)), r)
            End If
            Return r
        End Using
    End Function

    ''' <summary>Progress lines end with CR instead of LF, so both count as the end of a line.</summary>
    Private Async Function ReadAsync(s As StreamReader, take As Action(Of String)) As Task
        Dim buf(4095) As Char, line As New StringBuilder
        Do
            Dim n = Await s.ReadAsync(buf, 0, buf.Length).ConfigureAwait(False)
            If n = 0 Then Exit Do
            For i = 0 To n - 1
                If buf(i) = vbLf OrElse buf(i) = vbCr Then
                    take(line.ToString())
                    line.Clear()
                Else
                    line.Append(buf(i))
                End If
            Next
        Loop
        take(line.ToString())
    End Function

    Private Sub Kill(p As Process)
        Try
            p.Kill(True)
        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ComponentModel.Win32Exception
        End Try
    End Sub

    Public Sub StopAll()
        Dim l As Process()
        SyncLock Alive : l = Alive.ToArray() : End SyncLock
        For Each p In l : Kill(p) : Next
    End Sub
End Module
