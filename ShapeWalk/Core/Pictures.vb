Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports ImageMagick

''' <summary>A picture in memory: 3 bytes (r, g, b) per pixel.</summary>
Public Class Pixels
    Public W, H As Integer
    Public D As Byte()

    Public Shared Function Read(data As Byte(), longest As Integer) As Pixels
        Using m As New MagickImage(data)
            Return From(m, longest)
        End Using
    End Function

    Public Shared Function From(m As MagickImage, longest As Integer) As Pixels
        If longest > 0 AndAlso Math.Max(m.Width, m.Height) > longest Then m.Scale(New MagickGeometry(CUInt(longest), CUInt(longest)))
        m.Alpha(AlphaAction.Remove)
        Using px = m.GetPixelsUnsafe()
            Return New Pixels With {.W = CInt(m.Width), .H = CInt(m.Height), .D = px.ToByteArray(PixelMapping.RGB)}
        End Using
    End Function
End Class

Public Class PhotoNote
    Public Property File As String
    Public Property Sharpness As Double
    Public Property Blurry As Boolean
End Class

''' <summary>Everything between the user's files and the pictures the engines get.</summary>
Public Module Pictures
    Private ReadOnly PhotoTypes As String() = {".jpg", ".jpeg", ".png", ".tif", ".tiff", ".heic", ".heif", ".webp", ".bmp", ".avif"}
    Private ReadOnly VideoTypes As String() = {".mp4", ".mov", ".mkv", ".avi", ".webm", ".m4v", ".3gp", ".mts", ".m2ts"}

    Public Function IsPhoto(file As String) As Boolean
        Return PhotoTypes.Contains(Path.GetExtension(file).ToLowerInvariant())
    End Function
    Public Function IsVideo(file As String) As Boolean
        Return VideoTypes.Contains(Path.GetExtension(file).ToLowerInvariant())
    End Function

    ''' <summary>Copies photos into the project. The user's files are never changed.</summary>
    Public Function AddPhotos(p As Project, files As IEnumerable(Of String)) As Integer
        Dim n = 0
        For Each f In files.Where(AddressOf IsPhoto)
            Dim target = Path.Combine(p.Photos, Path.GetFileName(f)), i = 2
            Do While File.Exists(target)
                If New FileInfo(target).Length = New FileInfo(f).Length Then target = Nothing : Exit Do      ' added twice
                target = Path.Combine(p.Photos, $"{Path.GetFileNameWithoutExtension(f)}_{i}{Path.GetExtension(f)}")
                i += 1
            Loop
            If target Is Nothing Then Continue For
            File.Copy(f, target)
            n += 1
        Next
        Return n
    End Function

    ''' <summary>How sharp a picture is: how strongly neighbouring pixels differ, at one common size.</summary>
    Public Function Sharpness(p As Pixels) As Double
        Dim g(p.W * p.H - 1) As Integer
        For i = 0 To g.Length - 1 : g(i) = (p.D(i * 3) * 77 + p.D(i * 3 + 1) * 150 + p.D(i * 3 + 2) * 29) >> 8 : Next
        ' the sharpest tiles count: a blurred background is normal
        Const T As Integer = 8
        Dim tiles As New List(Of Double)
        For ty = 0 To T - 1
            For tx = 0 To T - 1
                Dim s = 0.0, q = 0.0, n = 0
                For y = Math.Max(1, ty * p.H \ T) To Math.Min(p.H - 2, (ty + 1) * p.H \ T - 1)
                    For x = Math.Max(1, tx * p.W \ T) To Math.Min(p.W - 2, (tx + 1) * p.W \ T - 1)
                        Dim i = y * p.W + x, l = 4 * g(i) - g(i - 1) - g(i + 1) - g(i - p.W) - g(i + p.W)
                        s += l : q += CDbl(l) * l : n += 1
                    Next
                Next
                If n > 0 Then tiles.Add(q / n - (s / n) * (s / n))
            Next
        Next
        tiles.Sort()
        Return tiles.Skip(tiles.Count * 3 \ 4).DefaultIfEmpty(0).Average()
    End Function

    ''' <summary>Marks photos that are much less sharp than the others.</summary>
    Public Sub MarkBlurry(notes As IList(Of PhotoNote))
        If notes.Count < 5 Then Return
        Dim mid = notes.Select(Function(n) n.Sharpness).OrderBy(Function(x) x).ElementAt(notes.Count \ 2)
        For Each n In notes : n.Blurry = n.Sharpness < mid * 0.2 : Next
    End Sub

    Public Function LongestSide(quality As String, engine As String) As Integer
        Select Case quality
            Case "fast" : Return 1600
            Case "high" : Return If(engine = "classic", 4000, 3200)
            Case Else : Return 2400
        End Select
    End Function

    ''' <summary>
    ''' Writes work\images\0001.jpg ...: upright, not larger than needed, without the place where they were taken.
    ''' Keeps the lens data, which helps to find the cameras. Returns True when all pictures come from one camera with one zoom.
    ''' </summary>
    Public Function Prepare(p As Project, files As String(), progress As Action(Of Double), ct As CancellationToken) As Boolean
        Dim out = Path.Combine(p.Work, "images")
        Directory.CreateDirectory(out)
        Dim side = LongestSide(p.Recipe.Quality, p.Recipe.Engine), done = 0
        Dim kinds As New Concurrent.ConcurrentDictionary(Of String, Integer)
        Dim threads = Math.Clamp(Environment.ProcessorCount \ 2, 1, 6)
        Parallel.For(0, files.Length, New ParallelOptions With {.MaxDegreeOfParallelism = threads, .CancellationToken = ct},
            Sub(i)
                Try
                    Using m As New MagickImage(files(i))
                        m.AutoOrient()
                        If Math.Max(m.Width, m.Height) > side Then m.Resize(New MagickGeometry(CUInt(side), CUInt(side)))
                        Dim old = m.GetExifProfile(), focal35 = 0, model = "", focal = ""
                        If old IsNot Nothing Then
                            Dim fresh As New ExifProfile
                            Dim f35 = old.GetValue(ExifTag.FocalLengthIn35mmFilm)
                            If f35 IsNot Nothing Then focal35 = f35.Value : fresh.SetValue(ExifTag.FocalLengthIn35mmFilm, f35.Value)
                            Dim fl = old.GetValue(ExifTag.FocalLength)
                            If fl IsNot Nothing Then focal = fl.Value.ToString() : fresh.SetValue(ExifTag.FocalLength, fl.Value)
                            Dim mk = old.GetValue(ExifTag.Make), md = old.GetValue(ExifTag.Model)
                            If mk IsNot Nothing Then fresh.SetValue(ExifTag.Make, mk.Value)
                            If md IsNot Nothing Then model = md.Value : fresh.SetValue(ExifTag.Model, md.Value)
                            m.Strip()
                            If fresh.Values.Any() Then m.SetProfile(fresh)
                        Else
                            m.Strip()
                        End If
                        m.ColorSpace = ColorSpace.sRGB
                        m.Alpha(AlphaAction.Remove)
                        m.Quality = 95
                        m.Write(Path.Combine(out, $"{i + 1:0000}.jpg"), MagickFormat.Jpeg)
                        kinds.TryAdd($"{m.Width}x{m.Height} {model} {focal35} {focal}", 0)
                    End Using
                Catch ex As MagickException
                    Log.Write("Photo could not be read: " & files(i), ex)
                    Throw New InvalidDataException(Lang.T("Δεν διαβάζεται η φωτογραφία ", "This photo can't be read: ") & Path.GetFileName(files(i)))
                End Try
                progress?.Invoke(Interlocked.Increment(done) / files.Length)
            End Sub)
        Return kinds.Count = 1
    End Function

    ''' <summary>
    ''' Takes pictures out of a video, evenly spread, and each time the sharpest of three. Returns how many.
    ''' </summary>
    Public Async Function FromVideoAsync(p As Project, video As String, wanted As Integer, progress As Action(Of Double), ct As CancellationToken) As Task(Of Integer)
        Dim ff = Tool.Find("ffmpeg", "ffmpeg")
        Dim head = Await Runner.RunAsync(ff, {"-hide_banner", "-i", video}, p.Dir, Nothing, ct, False)
        Dim t = Text.RegularExpressions.Regex.Match(head.Output, "Duration: (\d+):(\d+):([\d.]+)")
        If Not t.Success Then Throw New InvalidDataException(Lang.T("Δεν διαβάζεται το βίντεο ", "This video can't be read: ") & Path.GetFileName(video))
        Dim inv = Globalization.CultureInfo.InvariantCulture
        Dim seconds = Integer.Parse(t.Groups(1).Value) * 3600 + Integer.Parse(t.Groups(2).Value) * 60 + Double.Parse(t.Groups(3).Value, inv)
        Dim rate = Math.Min(30, wanted * 3 / Math.Max(0.5, seconds))
        Dim tmp = Path.Combine(p.Dir, "video-" & Guid.NewGuid().ToString("N").Substring(0, 8))
        Directory.CreateDirectory(tmp)
        Try
            Dim r = Await Runner.RunAsync(ff, {"-hide_banner", "-y", "-i", video, "-vf", "fps=" & rate.ToString("0.####", inv), "-q:v", "2", Path.Combine(tmp, "%06d.jpg")}, p.Dir,
                Sub(line)
                    Dim q = Text.RegularExpressions.Regex.Match(line, "time=(\d+):(\d+):([\d.]+)")
                    If q.Success Then progress?.Invoke(0.7 * Math.Min(1, (Integer.Parse(q.Groups(1).Value) * 3600 + Integer.Parse(q.Groups(2).Value) * 60 + Double.Parse(q.Groups(3).Value, inv)) / seconds))
                End Sub, ct)
            Return Await Task.Run(
                Function()
                    Dim files = Directory.GetFiles(tmp, "*.jpg").OrderBy(Function(f) f, StringComparer.Ordinal).ToArray()
                    Dim sharp(Math.Max(0, files.Length - 1)) As Double, done = 0
                    Parallel.For(0, files.Length, New ParallelOptions With {.CancellationToken = ct, .MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount \ 2)},
                        Sub(i)
                            Using m As New MagickImage(files(i)) : sharp(i) = Sharpness(Pixels.From(m, 960)) : End Using
                            progress?.Invoke(0.7 + 0.3 * Interlocked.Increment(done) / files.Length)
                        End Sub)
                    Dim stem = Fmt.SafeName(Path.GetFileNameWithoutExtension(video)), n = 0
                    For i = 0 To files.Length - 1 Step 3
                        Dim best = Enumerable.Range(i, Math.Min(3, files.Length - i)).OrderByDescending(Function(k) sharp(k)).First()
                        n += 1
                        File.Move(files(best), Path.Combine(p.Photos, $"{stem}_{n:0000}.jpg"), True)
                    Next
                    Return n
                End Function, ct)
        Finally
            Try
                Directory.Delete(tmp, True)
            Catch ex As IOException
                Log.Write("Temporary pictures stayed: " & tmp, ex)
            End Try
        End Try
    End Function
End Module
