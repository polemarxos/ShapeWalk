Imports System.IO
Imports System.IO.Compression
Imports System.Net
Imports System.Net.Http
Imports System.Net.Http.Headers
Imports System.Security.Cryptography
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>A file the app needs, with its exact version and checksum. Everything goes into "tools" next to ShapeWalk.exe.</summary>
Public Class Asset
    Public Property Id As String
    Public Property Title As String
    Public Property Url As String
    Public Property Sha256 As String
    Public Property Size As Long
    ''' <summary>Folder inside "tools".</summary>
    Public Property Folder As String
    ''' <summary>For archives: path inside the archive -> file name. Empty: the download itself is the file.</summary>
    Public Property Extract As Dictionary(Of String, String)
    Public Property FileName As String
    ''' <summary>An archive whose files all go into the folder.</summary>
    Public Property UnpackAll As Boolean
    Public Property Is7z As Boolean

    Public Function Target() As String
        Return Path.Combine(Paths.Tools, Folder, If(FileName, If(Extract Is Nothing, "", Extract.Values.First())))
    End Function

    Public Function IsInstalled() As Boolean
        Dim dir = Path.Combine(Paths.Tools, Folder)
        If Extract Is Nothing AndAlso Not UnpackAll Then
            Dim f As New FileInfo(Path.Combine(dir, FileName))
            Return f.Exists AndAlso f.Length = Size
        End If
        Dim marker = Path.Combine(dir, Id & ".ok")
        If Not File.Exists(marker) OrElse File.ReadAllText(marker).Trim() <> Sha256 Then Return False
        Return UnpackAll OrElse Extract.Values.All(Function(v) File.Exists(Path.Combine(dir, v)))
    End Function

    Private Const Hub As String = "https://github.com/"
    Private Const Nuget As String = "https://api.nuget.org/v3-flatcontainer/"

    Public Shared ReadOnly All As Asset() = {
        New Asset With {.Id = "spirula", .Title = "Spirula Studio 2026.11.27", .Folder = "spirula", .UnpackAll = True, .Size = 88478341,
            .Url = Hub & "harry7557558/spirula-studio/releases/download/v2026.11.27/spirula-2026.11.27-windows-vulkan-x86_64.zip",
            .Sha256 = "0b728d3dcb50a1f1569dd2b64d5de18ffcf3905932908d52a4b723cdd5b54236"},
        New Asset With {.Id = "colmap-cuda", .Title = "COLMAP 4.2.1 (NVIDIA)", .Folder = "colmap-cuda", .UnpackAll = True, .Size = 414666626,
            .Url = Hub & "colmap/colmap/releases/download/4.2.1/colmap-x64-windows-cuda.zip",
            .Sha256 = "e9c5cbd84c2ea986d2e970a2473fc2d2e6b34a2cdcf5d3df2765c319a63af881"},
        New Asset With {.Id = "colmap-cpu", .Title = "COLMAP 4.2.1", .Folder = "colmap-cpu", .UnpackAll = True, .Size = 127731595,
            .Url = Hub & "colmap/colmap/releases/download/4.2.1/colmap-x64-windows-nocuda.zip",
            .Sha256 = "c493d88cb4a43f21afba42cb55bf786e5434a0420e73db0ba1454c5d8b3686ae"},
        New Asset With {.Id = "openmvs-cuda", .Title = "OpenMVS 2.4.0 (NVIDIA)", .Folder = "openmvs-cuda", .UnpackAll = True, .Is7z = True, .Size = 11324621,
            .Url = Hub & "cdcseacave/openMVS/releases/download/v2.4.0/OpenMVS_Windows_x64_CUDA.7z",
            .Sha256 = "6aac6b14ef478e501d2514cd1d74ed20e659b53b3bc2835d45a473ddfb921621"},
        New Asset With {.Id = "openmvs-cpu", .Title = "OpenMVS 2.4.0", .Folder = "openmvs-cpu", .UnpackAll = True, .Size = 22334669,
            .Url = Hub & "cdcseacave/openMVS/releases/download/v2.4.0/OpenMVS_Windows_x64.zip",
            .Sha256 = "0c31660c15c9ebc4c106873cf67564d9570d404aef7a6403451da1b6178b2167"},
        New Asset With {.Id = "ffmpeg", .Title = "FFmpeg", .Folder = "ffmpeg", .Size = 38893844,
            .Url = "https://files.pythonhosted.org/packages/d9/07/73b19acba7237928a8199c5526d9370b842bf51db457c4cbe835d7d2b9cd/imageio_ffmpeg-0.8.2-py3-none-win_amd64.whl",
            .Sha256 = "c5d528e1daa9c17c71d7a600c31e1a0983ca739a20dd014159b2b7431b0b1ea7",
            .Extract = New Dictionary(Of String, String) From {{"imageio_ffmpeg/binaries/ffmpeg-win-x86_64-*.exe", "ffmpeg.exe"}}},
        New Asset With {.Id = "onnxruntime", .Title = "ONNX Runtime", .Folder = "onnxruntime", .Size = 0,
            .Url = Nuget & "microsoft.ml.onnxruntime.directml/1.24.4/microsoft.ml.onnxruntime.directml.1.24.4.nupkg",
            .Sha256 = "57e9f11b73437bef7a309496135d4c1f96b1a8e9ddba60013fa27bfc1d788681",
            .Extract = New Dictionary(Of String, String) From {{"runtimes/win-x64/native/onnxruntime.dll", "onnxruntime.dll"}, {"runtimes/win-x64/native/onnxruntime_providers_shared.dll", "onnxruntime_providers_shared.dll"}}},
        New Asset With {.Id = "directml", .Title = "DirectML", .Folder = "onnxruntime", .Size = 0,
            .Url = Nuget & "microsoft.ai.directml/1.15.4/microsoft.ai.directml.1.15.4.nupkg",
            .Sha256 = "4e7cb7ddce8cf837a7a75dc029209b520ca0101470fcdf275c1f49736a3615b9",
            .Extract = New Dictionary(Of String, String) From {{"bin/x64-win/DirectML.dll", "DirectML.dll"}}},
        New Asset With {.Id = "birefnet", .Title = "BiRefNet lite 512", .Folder = "models", .FileName = "birefnet_lite_512.onnx", .Size = 191877254,
            .Url = "https://huggingface.co/camclo/birefnet-lite-512/resolve/78e0f862c4ca0333f15cc60a9b83b6b757628433/onnx/model.onnx",
            .Sha256 = "1cb0fb360dadd15af77c639085d77a9df67db0c64315560c3de005f676345ac2"}
    }

    Public Shared Function ById(id As String) As Asset
        Return All.First(Function(a) a.Id = id)
    End Function

    Public Shared Function Missing(ids As IEnumerable(Of String)) As List(Of Asset)
        Return ids.Distinct().Select(Function(i) ById(i)).Where(Function(a) Not a.IsInstalled()).ToList()
    End Function
End Class

Public Class DownloadProgress
    Public Property Title As String
    Public Property Done As Long
    Public Property Total As Long
    Public Property BytesPerSecond As Double
    Public Property Checking As Boolean
End Class

Public Module Downloader
    Private ReadOnly Http As HttpClient = MakeClient()

    Private Function MakeClient() As HttpClient
        Dim c As New HttpClient(New SocketsHttpHandler With {.ConnectTimeout = TimeSpan.FromSeconds(30), .AutomaticDecompression = DecompressionMethods.None}) With {.Timeout = Timeout.InfiniteTimeSpan}
        c.DefaultRequestHeaders.UserAgent.ParseAdd("ShapeWalk/1.0")
        Return c
    End Function

    ''' <summary>Downloads, checks and unpacks every file that is missing.</summary>
    Public Async Function EnsureAsync(ids As IEnumerable(Of String), progress As Action(Of DownloadProgress), ct As CancellationToken) As Task
        For Each a In Asset.Missing(ids)
            Await FetchAsync(a, progress, ct).ConfigureAwait(False)
        Next
    End Function

    Private Async Function FetchAsync(a As Asset, progress As Action(Of DownloadProgress), ct As CancellationToken) As Task
        Dim dir = Path.Combine(Paths.Tools, a.Folder)
        Directory.CreateDirectory(dir)
        ' the checksum in the name means that a half download of another version is never continued
        Dim part = Path.Combine(dir, a.Id & "-" & a.Sha256.Substring(0, 8) & ".part")
        CheckSpace(dir, a, If(File.Exists(part), New FileInfo(part).Length, 0L))
        Log.Write("Downloading " & a.Id & " from " & a.Url)
        Dim attempt = 0
        Do
            attempt += 1
            Dim failure As Exception = Nothing
            Try
                Await DownloadAsync(a, part, progress, ct).ConfigureAwait(False)
            Catch ex As OperationCanceledException When ct.IsCancellationRequested
                Throw
            Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is OperationCanceledException
                failure = ex
            End Try
            If failure Is Nothing Then
                progress?.Invoke(New DownloadProgress With {.Title = a.Title, .Done = 1, .Total = 1, .Checking = True})
                Dim actual = Await HashAsync(part, ct).ConfigureAwait(False)
                If actual = a.Sha256 Then Exit Do
                File.Delete(part)
                failure = New InvalidDataException(Lang.T("Το αρχείο που κατέβηκε δεν είναι σωστό: ", "The downloaded file is not correct: ") & a.Title)
            End If
            Log.Write($"Download of {a.Id}, attempt {attempt} failed", failure)
            If attempt >= 4 Then Throw New IOException(Lang.T("Δεν ολοκληρώθηκε η λήψη του ", "Could not download ") & a.Title & ". " & Lang.T("Έλεγξε τη σύνδεση και δοκίμασε ξανά: η λήψη θα συνεχίσει από εκεί που έμεινε.", "Check your connection and try again: the download continues where it stopped."), failure)
            Await Task.Delay(1500 * attempt, ct).ConfigureAwait(False)
        Loop
        Await Task.Run(Sub() Install(a, part, dir), ct).ConfigureAwait(False)
        Log.Write("Installed " & a.Id)
    End Function

    Private Sub CheckSpace(dir As String, a As Asset, already As Long)
        Dim free As Long
        Try
            free = New DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))).AvailableFreeSpace
        Catch
            Return
        End Try
        Dim need = Math.Max(a.Size, 60L << 20) * If(a.Extract Is Nothing AndAlso Not a.UnpackAll, 1, 3) - already + (100L << 20)
        If free < need Then Throw New IOException(Lang.T($"Δεν υπάρχει αρκετός χώρος στον δίσκο: χρειάζονται {Fmt.Bytes(need)} και υπάρχουν {Fmt.Bytes(free)}.", $"Not enough disk space: {Fmt.Bytes(need)} needed, {Fmt.Bytes(free)} free."))
    End Sub

    Private Async Function DownloadAsync(a As Asset, part As String, progress As Action(Of DownloadProgress), ct As CancellationToken) As Task
        Dim have = If(File.Exists(part), New FileInfo(part).Length, 0L)
        If a.Extract Is Nothing AndAlso Not a.UnpackAll AndAlso a.Size > 0 AndAlso have = a.Size Then Return
        Using req As New HttpRequestMessage(HttpMethod.Get, a.Url)
            If have > 0 Then req.Headers.Range = New RangeHeaderValue(have, Nothing)
            Using resp = Await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(False)
                If resp.StatusCode = HttpStatusCode.RequestedRangeNotSatisfiable Then Return ' already complete; the checksum decides
                resp.EnsureSuccessStatusCode()
                If resp.StatusCode <> HttpStatusCode.PartialContent Then have = 0
                Dim total = have + If(resp.Content.Headers.ContentLength, 0L)
                Dim clock = Stopwatch.StartNew()
                Dim lastShown = -1000L, got = 0L
                Using src = Await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(False),
                      dst As New FileStream(part, If(have > 0, FileMode.Append, FileMode.Create), FileAccess.Write, FileShare.None, 1 << 20)
                    Dim buf(131071) As Byte
                    Do
                        Dim n As Integer
                        ' a connection that goes quiet for 40 seconds counts as lost
                        Using quiet = CancellationTokenSource.CreateLinkedTokenSource(ct)
                            quiet.CancelAfter(TimeSpan.FromSeconds(40))
                            n = Await src.ReadAsync(buf.AsMemory(), quiet.Token).ConfigureAwait(False)
                        End Using
                        If n = 0 Then Exit Do
                        dst.Write(buf, 0, n)
                        got += n
                        If clock.ElapsedMilliseconds - lastShown > 200 Then
                            lastShown = clock.ElapsedMilliseconds
                            progress?.Invoke(New DownloadProgress With {.Title = a.Title, .Done = have + got, .Total = total, .BytesPerSecond = got / Math.Max(0.2, clock.Elapsed.TotalSeconds)})
                        End If
                    Loop
                End Using
                If total > 0 AndAlso have + got < total Then Throw New IOException("The connection closed early.")
            End Using
        End Using
    End Function

    Private Async Function HashAsync(file As String, ct As CancellationToken) As Task(Of String)
        Using fs As New FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, True)
            Return Convert.ToHexString(Await SHA256.HashDataAsync(fs, ct).ConfigureAwait(False)).ToLowerInvariant()
        End Using
    End Function

    Private Sub Install(a As Asset, part As String, dir As String)
        If a.UnpackAll Then
            If a.Is7z Then
                Unpack7z(part, dir)
            Else
                ZipFile.ExtractToDirectory(part, dir, True)
            End If
            File.WriteAllText(Path.Combine(dir, a.Id & ".ok"), a.Sha256)
            File.Delete(part)
            Return
        End If
        If a.Extract Is Nothing Then
            File.Move(part, Path.Combine(dir, a.FileName), True)
            Return
        End If
        Using z = ZipFile.OpenRead(part)
            For Each pair In a.Extract
                Dim star = pair.Key.IndexOf("*"c)
                Dim e = z.Entries.FirstOrDefault(Function(x) If(star < 0, x.FullName = pair.Key, x.FullName.StartsWith(pair.Key.Substring(0, star)) AndAlso x.FullName.EndsWith(pair.Key.Substring(star + 1))))
                If e Is Nothing Then Throw New InvalidDataException(pair.Key & " is missing from the download of " & a.Title)
                Dim target = Path.Combine(dir, pair.Value)
                Directory.CreateDirectory(Path.GetDirectoryName(target))
                e.ExtractToFile(target, True)
            Next
        End Using
        File.WriteAllText(Path.Combine(dir, a.Id & ".ok"), a.Sha256)
        File.Delete(part)
    End Sub

    ''' <summary>Windows 10 and 11 have a tar.exe that also reads 7z.</summary>
    Private Sub Unpack7z(archive As String, dir As String)
        Dim tar = Path.Combine(Environment.SystemDirectory, "tar.exe")
        Dim info As New ProcessStartInfo(If(File.Exists(tar), tar, "tar")) With {.UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardError = True}
        For Each x In {"-xf", archive, "-C", dir} : info.ArgumentList.Add(x) : Next
        Using p = Process.Start(info)
            Dim err = p.StandardError.ReadToEnd()
            p.WaitForExit()
            If p.ExitCode <> 0 Then Throw New IOException(Lang.T("Δεν αποσυμπιέστηκε το αρχείο: ", "Could not unpack the file: ") & err.Trim())
        End Using
    End Sub
End Module
