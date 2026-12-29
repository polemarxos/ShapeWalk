Imports System.IO
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks
Imports ImageMagick

''' <summary>From photos to a model, with the engine the user chose.</summary>
Public Class Builder
    Private ReadOnly _p As Project
    Private ReadOnly _r As Recipe
    Private ReadOnly _say As Action(Of String, Double)
    Private ReadOnly _ct As CancellationToken
    Private _title As String, _from, _to As Double
    ''' <summary>Things the user should know although it worked.</summary>
    Public ReadOnly Property Notes As New List(Of String)

    ''' <param name="say">Gets the name of the step and the whole progress from 0 to 1.</param>
    Public Sub New(p As Project, say As Action(Of String, Double), ct As CancellationToken)
        _p = p : _r = p.Recipe : _say = say : _ct = ct
    End Sub

    ''' <summary>What this recipe downloads into "tools" at the first use.</summary>
    Public Shared Function Needs(r As Recipe, nvidia As Boolean) As String()
        Dim l As New List(Of String)
        If r.Engine = "spirula" Then
            l.Add("spirula")
        ElseIf nvidia Then
            l.AddRange({"colmap-cuda", "openmvs-cuda"})
        Else
            l.AddRange({"colmap-cpu", "openmvs-cpu"})
        End If
        If r.RemoveBackground OrElse r.Turntable Then l.AddRange({"onnxruntime", "directml", "birefnet"})
        Return l.ToArray()
    End Function

    Public Shared Function HasNvidia() As Boolean
        Return OperatingSystem.IsWindows() AndAlso Gpu.List().Any(Function(g) g.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
    End Function

    Private Sub Step_(title As String, from As Double, upTo As Double)
        _title = title : _from = from : _to = upTo
        Log.Write("Step: " & title)
        _say(title, from)
    End Sub

    Private Sub Part(x As Double)
        _say(_title, _from + (_to - _from) * Math.Clamp(x, 0, 1))
    End Sub

    ''' <summary>"[12/80]", "step 300/15000" or "45.2%" in the text of an engine.</summary>
    Friend Shared Function ReadProgress(line As String) As Double
        Dim m = Regex.Match(line, "(\d+)\s*/\s*(\d+)")
        If m.Success Then
            Dim a = Double.Parse(m.Groups(1).Value), b = Double.Parse(m.Groups(2).Value)
            If b > 1 AndAlso a <= b Then Return a / b
        End If
        m = Regex.Match(line, "(\d{1,3}(?:\.\d+)?)\s*%")
        If m.Success Then
            Dim v = Double.Parse(m.Groups(1).Value, Globalization.CultureInfo.InvariantCulture)
            If v <= 100 Then Return v / 100
        End If
        Return -1
    End Function

    Private Function Run(folder As String, name As String, ParamArray args As String()) As Task(Of ToolResult)
        Return Runner.RunAsync(Tool.Find(folder, name), args, _p.Work, Sub(line)
                                                                          Dim x = ReadProgress(line)
                                                                          If x >= 0 Then Part(x)
                                                                      End Sub, _ct)
    End Function

    Public Async Function BuildAsync() As Task
        Dim files = _p.PhotoFiles()
        If files.Length < 8 Then Throw New InvalidOperationException(Lang.T($"Χρειάζονται τουλάχιστον 8 φωτογραφίες και υπάρχουν {files.Length}. Το καλύτερο είναι 40 έως 100.", $"At least 8 photos are needed and there are {files.Length}. 40 to 100 work best."))
        Dim work = _p.Work
        If Directory.Exists(work) Then Await Task.Run(Sub() Directory.Delete(work, True))
        Directory.CreateDirectory(work)

        Step_(Lang.T("Προετοιμασία φωτογραφιών", "Preparing photos"), 0, 0.04)
        Dim oneCamera = Await Task.Run(Function() Pictures.Prepare(_p, files, AddressOf Part, _ct))

        Dim masks = _r.RemoveBackground OrElse _r.Turntable
        If masks Then
            Step_(Lang.T("Αφαίρεση φόντου", "Removing the background"), 0.04, 0.14)
            Dim kept = Await Task.Run(Function()
                                          Using k As New Masker : Return k.MakeAll(Path.Combine(_p.Work, "images"), Path.Combine(_p.Work, "masks"), AddressOf Part, _ct) : End Using
                                      End Function)
            Dim empty = kept.Where(Function(x) x < 0.002).Count()
            If empty > kept.Count \ 2 Then Throw New InvalidOperationException(Lang.T("Δεν ξεχώρισε το αντικείμενο από το φόντο. Κλείσε το «Αφαίρεση φόντου» και δοκίμασε ξανά.", "The object could not be told apart from the background. Turn off ""Remove background"" and try again."))
            If empty > 0 Then Notes.Add(Lang.T($"Σε {empty} φωτογραφίες δεν βρέθηκε αντικείμενο.", $"No object was found in {empty} photos."))
        End If

        Dim out = Path.Combine(_p.Work, "out")
        Directory.CreateDirectory(out)
        Dim obj = If(_r.Engine = "spirula", Await SpirulaAsync(out, oneCamera, masks), Await ClassicAsync(out, oneCamera, masks, files.Length))

        Step_(Lang.T("Τελευταίες διορθώσεις", "Finishing"), 0.98, 1)
        Await Task.Run(Sub() Finish(obj))
        _say(Lang.T("Έτοιμο", "Done"), 1)
    End Function

    ' ---------- Spirula Studio ----------

    Private Async Function SpirulaAsync(out As String, oneCamera As Boolean, masks As Boolean) As Task(Of String)
        Step_(Lang.T("Εύρεση θέσεων κάμερας", "Finding the camera positions"), 0.14, 0.3)
        Dim a As New List(Of String) From {"sfm", "auto", "images", "-o", ".", "--quality", If(_r.Quality = "fast", "medium", "high"), "--camera-mode", If(oneCamera, "single", "image")}
        If Not _r.Turntable Then a.Add("--no-masks")
        Dim r = Await Runner.RunAsync(Tool.Find("spirula", "spirula"), a, _p.Work, Sub(line)
                                                                                      Dim x = ReadProgress(line)
                                                                                      If x >= 0 Then Part(x)
                                                                                  End Sub, _ct, False)
        If r.ExitCode = 2 OrElse Not Directory.Exists(Path.Combine(_p.Work, "sparse", "0")) Then
            Log.Write(r.Output)
            If r.ExitCode = 1 Then Throw New ToolFailed("Spirula Studio: " & LastLines(r.Output), r)
            Throw NoCameras()
        End If
        If r.ExitCode = 3 Then Notes.Add(Lang.T("Ταίριαξαν λίγες φωτογραφίες, οπότε μπορεί να λείπουν μέρη.", "Few photos matched, so parts may be missing."))

        Step_(Lang.T("Δημιουργία μοντέλου", "Building the model"), 0.3, 0.85)
        Dim steps = If(_r.Quality = "fast", "low", If(_r.Quality = "high", "high", "medium"))
        Dim preset = If(_r.Goal = "look", If(masks, "centered-object", "3dgs"), "meshing")
        a = New List(Of String) From {"train", preset, "--data", ".", "--output-dir-prefix", "out", "--output-dir-name", "splat", "--quality", steps,
            "--mask-mode", If(masks, "segment", "off"), "--background-mode", "black", "--disable-viewer", "1", "--keep-viewer-alive", "0", "--export-y-up", "0", "--eval-lpips", "0"}
        Await Run("spirula", "spirula", a.ToArray())

        Step_(Lang.T("Επιφάνεια και χρώματα", "Surface and colours"), 0.85, 0.98)
        Dim target = Path.Combine(out, "model")
        Await Run("spirula", "spirula", "mesh", Path.Combine("out", "splat"), "--data", ".", "--output", target, "--format", "obj", "--color", "texture", "--texture-size", If(_r.Quality = "high", "8192", "4096"))
        Dim obj = Directory.GetFiles(out, "*.obj").FirstOrDefault()
        If obj Is Nothing Then Throw New FileNotFoundException(Lang.T("Το Spirula Studio δεν έγραψε μοντέλο.", "Spirula Studio wrote no model."))
        Return obj
    End Function

    ' ---------- COLMAP + OpenMVS ----------

    Private Async Function ClassicAsync(out As String, oneCamera As Boolean, masks As Boolean, count As Integer) As Task(Of String)
        Dim nv = HasNvidia(), co = If(nv, "colmap-cuda", "colmap-cpu"), mvs = If(nv, "openmvs-cuda", "openmvs-cpu"), card = If(nv, "1", "0")
        Dim side = If(_r.Quality = "fast", "1600", If(_r.Quality = "high", "3200", "2400"))
        Step_(Lang.T("Αναζήτηση σημείων", "Looking for details"), 0.14, 0.22)
        Dim a As New List(Of String) From {"feature_extractor", "--database_path", "colmap.db", "--image_path", "images", "--ImageReader.camera_model", "OPENCV",
            "--ImageReader.single_camera", If(oneCamera, "1", "0"), "--FeatureExtraction.use_gpu", card, "--FeatureExtraction.max_image_size", side}
        If _r.Turntable Then a.AddRange({"--ImageReader.mask_path", "masks"})
        Await Run(co, "colmap", a.ToArray())
        Step_(Lang.T("Σύγκριση φωτογραφιών", "Comparing photos"), 0.22, 0.34)
        ' every photo with every other one is best, but takes too long for hundreds of them
        If count <= 250 Then
            Await Run(co, "colmap", "exhaustive_matcher", "--database_path", "colmap.db", "--FeatureMatching.use_gpu", card)
        Else
            Await Run(co, "colmap", "sequential_matcher", "--database_path", "colmap.db", "--FeatureMatching.use_gpu", card, "--SequentialMatching.overlap", "20")
        End If
        Step_(Lang.T("Εύρεση θέσεων κάμερας", "Finding the camera positions"), 0.34, 0.42)
        Directory.CreateDirectory(Path.Combine(_p.Work, "sparse"))
        Dim done = 0
        Dim r = Await Runner.RunAsync(Tool.Find(co, "colmap"), {"mapper", "--database_path", "colmap.db", "--image_path", "images", "--output_path", "sparse"}, _p.Work,
            Sub(line)
                If line.Contains("Registering image") OrElse line.Contains("Registering frame") Then done += 1 : Part(done / count)
            End Sub, _ct, False)
        Dim best As String = Nothing, most = 0
        For Each d In Directory.GetDirectories(Path.Combine(_p.Work, "sparse"))
            Dim n = Cameras.Count(d)
            If n > most Then most = n : best = Path.Combine("sparse", Path.GetFileName(d))
        Next
        If best Is Nothing OrElse most < 5 Then Log.Write(r.Output) : Throw NoCameras()
        If most < count * 0.7 Then Notes.Add(Lang.T($"Ταίριαξαν {most} από τις {count} φωτογραφίες, οπότε μπορεί να λείπουν μέρη.", $"{most} of the {count} photos matched, so parts may be missing."))

        Step_(Lang.T("Ίσιωμα φωτογραφιών", "Straightening photos"), 0.42, 0.46)
        Await Run(co, "colmap", "image_undistorter", "--image_path", "images", "--input_path", best, "--output_path", "dense", "--output_type", "COLMAP")
        If masks Then
            ' the masks go through the same change as the photos
            Await Task.Run(Sub() MaskPictures())
            Await Run(co, "colmap", "image_undistorter", "--image_path", "maskpics", "--input_path", best, "--output_path", "densemask", "--output_type", "COLMAP")
            Await Task.Run(Sub() CleanMasks())
        End If
        Await Run(mvs, "InterfaceCOLMAP", "-w", _p.Work, "-i", "dense", "-o", "scene.mvs")

        Step_(Lang.T("Υπολογισμός βάθους", "Measuring depth"), 0.46, 0.72)
        Dim level = If(_r.Quality = "high", "0", If(_r.Quality = "fast", "2", "1"))
        a = New List(Of String) From {"-w", _p.Work, "-i", "scene.mvs", "-o", "scene_dense.mvs", "--resolution-level", level, "--max-resolution", side, "--remove-dmaps", "1"}
        If masks Then a.AddRange({"--mask-path", Path.Combine(_p.Work, "mvsmasks") & Path.DirectorySeparatorChar, "--ignore-mask-label", "0"})
        Await WithCard(mvs, "DensifyPointCloud", a)

        Step_(Lang.T("Δημιουργία επιφάνειας", "Building the surface"), 0.72, 0.8)
        Await WithCard(mvs, "ReconstructMesh", New List(Of String) From {"-w", _p.Work, "-i", "scene_dense.mvs", "-p", "scene_dense.ply", "-o", "scene_mesh.ply"})
        Dim surface = "scene_mesh.ply"
        If _r.Quality <> "fast" Then
            Step_(Lang.T("Περισσότερη λεπτομέρεια", "Adding detail"), 0.8, 0.92)
            Dim worked = True
            Try
                Await Run(mvs, "RefineMesh", "-w", _p.Work, "-i", "scene.mvs", "-m", "scene_mesh.ply", "-o", "scene_refined.ply", "--resolution-level", If(_r.Quality = "high", "0", "1"), "--max-face-area", "16", "--scales", If(_r.Quality = "high", "2", "1"))
            Catch ex As ToolFailed
                worked = False
                Log.Write("Going on without the extra detail", ex)
            End Try
            If worked AndAlso File.Exists(Path.Combine(_p.Work, "scene_refined.ply")) Then surface = "scene_refined.ply"
        End If
        Step_(Lang.T("Χρώματα", "Colours"), 0.92, 0.98)
        Dim paint = New List(Of String) From {"-w", _p.Work, "-i", "scene.mvs", "-m", surface, "-o", Path.Combine("out", "model.mvs"), "--export-type", "obj", "--max-texture-size", If(_r.Quality = "high", "8192", "4096")}
        Await WithCard(mvs, "TextureMesh", New List(Of String)(paint))
        Dim first = Directory.GetFiles(out, "*.obj").FirstOrDefault()
        If first IsNot Nothing AndAlso Await Task.Run(Function() Colours.BlackPart(first) > 0.15) Then
            Log.Write("The colours came out black: once more, without evening out the light between photos")
            paint.AddRange({"--global-seam-leveling", "0", "--local-seam-leveling", "0"})
            Await WithCard(mvs, "TextureMesh", paint)
        End If
        Dim obj = Directory.GetFiles(out, "*.obj").FirstOrDefault()
        If obj Is Nothing Then Throw New FileNotFoundException(Lang.T("Το OpenMVS δεν έγραψε μοντέλο.", "OpenMVS wrote no model."))
        Return obj
    End Function

    ''' <summary>When a step fails on the graphics card (too little memory, old driver) it runs once more on the processor.</summary>
    Private Async Function WithCard(folder As String, name As String, a As List(Of String)) As Task
        If folder.EndsWith("-cuda") Then
            Try
                Await Run(folder, name, a.ToArray())
                Return
            Catch ex As ToolFailed
                Log.Write(name & " failed on the graphics card, trying the processor", ex)
            End Try
            Dim slow = Lang.T("Ένα βήμα δεν έγινε στην κάρτα γραφικών και έγινε στον επεξεργαστή.", "One step did not work on the graphics card and ran on the processor.")
            If Not Notes.Contains(slow) Then Notes.Add(slow)
            a.AddRange({"--cuda-device", "-2"})
        End If
        Await Run(folder, name, a.ToArray())
    End Function

    Private Sub MaskPictures()
        Dim dir = Path.Combine(_p.Work, "maskpics")
        Directory.CreateDirectory(dir)
        For Each f In Directory.GetFiles(Path.Combine(_p.Work, "masks"), "*.png")
            Using m As New MagickImage(f)
                m.Quality = 100
                m.ColorType = ColorType.TrueColor
                m.Write(Path.Combine(dir, Path.GetFileNameWithoutExtension(f)), MagickFormat.Jpeg)
            End Using
        Next
    End Sub

    ''' <summary>OpenMVS wants 0001.mask.png with one byte per pixel: 0 = leave out.</summary>
    Private Sub CleanMasks()
        Dim dir = Path.Combine(_p.Work, "mvsmasks")
        Directory.CreateDirectory(dir)
        For Each f In Directory.GetFiles(Path.Combine(_p.Work, "densemask", "images"), "*.jpg")
            Using m As New MagickImage(f)
                m.Grayscale()
                m.Threshold(New Percentage(50))
                m.Depth = 8
                m.Write(Path.Combine(dir, Path.GetFileNameWithoutExtension(f) & ".mask.png"), MagickFormat.Png8)
            End Using
        Next
    End Sub

    ' ---------- end ----------

    Private Shared Function LastLines(t As String) As String
        Return String.Join(vbLf, t.Split(vbLf(0)).TakeLast(5))
    End Function

    Private Shared Function NoCameras() As Exception
        Return New InvalidOperationException(Lang.T("Οι φωτογραφίες δεν ταιριάζουν μεταξύ τους. Τράβηξε περισσότερες, με μικρά βήματα γύρω από το αντικείμενο: κάθε φωτογραφία να δείχνει και ό,τι έδειχνε η προηγούμενη.",
            "The photos don't match each other. Take more, in small steps around the object: every photo should also show what the one before it showed."))
    End Function

    Private Sub Finish(obj As String)
        Dim m = MeshFiles.LoadObj(obj).Weld()
        Dim up = If(_r.Engine = "spirula", New V3(0, 0, 1), Cameras.Up(Path.Combine(_p.Work, "dense", "sparse")))
        MeshTools.Turn(m, up, New V3(0, 1, 0))
        ' a room may be in several pieces; an object is one
        m = MeshTools.DropSmall(m, If(_r.Subject = "room", 0.001, If(_r.RemoveBackground, 0.05, 0.02)))
        ' middle on the floor, and a size that is easy to handle: the largest side is 1
        Dim lo, hi As V3
        m.Bounds(lo, hi)
        Dim k = 1 / Math.Max(1.0E-12, Math.Max(hi.X - lo.X, Math.Max(hi.Y - lo.Y, hi.Z - lo.Z)))
        For i = 0 To m.P.Count - 1 : m.P(i) = (m.P(i) - New V3((lo.X + hi.X) / 2, lo.Y, (lo.Z + hi.Z) / 2)) * k : Next
        MeshFiles.PaintPoints(m)
        Dim dir = Path.GetDirectoryName(_p.ModelFile), fresh = Path.Combine(_p.Dir, "model.new")
        If Directory.Exists(fresh) Then Directory.Delete(fresh, True)
        Directory.CreateDirectory(Path.Combine(fresh, "original"))
        MeshFiles.SaveObj(m, Path.Combine(fresh, "original", "model.obj"))
        MeshFiles.SaveObj(m, Path.Combine(fresh, "model.obj"))
        Dim splat = Path.Combine(_p.Work, "out", "splat", "splat.ply")
        If _r.Engine = "spirula" AndAlso File.Exists(splat) Then File.Copy(splat, Path.Combine(fresh, "splat.ply"))
        If Directory.Exists(dir) Then Directory.Delete(dir, True)
        Directory.Move(fresh, dir)
        _p.MmPerUnit = 0
        _p.MadeWith = _r.Engine
        _p.MadeOn = Date.Now
        _p.Save()
    End Sub
End Class

''' <summary>Reads the camera positions that COLMAP writes (images.bin).</summary>
Public Module Cameras
    Public Function Count(dir As String) As Integer
        Dim f = Path.Combine(dir, "images.bin")
        If Not File.Exists(f) Then Return 0
        Using r As New BinaryReader(File.OpenRead(f)) : Return CInt(r.ReadUInt64()) : End Using
    End Function

    ''' <summary>The direction that was up for most cameras.</summary>
    Public Function Up(dir As String) As V3
        Dim f = Path.Combine(dir, "images.bin"), s As New V3
        If Not File.Exists(f) Then Return New V3(0, -1, 0)
        Using r As New BinaryReader(New BufferedStream(File.OpenRead(f), 1 << 16))
            Dim n = r.ReadUInt64()
            For i = 1UL To n
                r.ReadUInt32()
                Dim w = r.ReadDouble(), x = r.ReadDouble(), y = r.ReadDouble(), z = r.ReadDouble()
                For k = 1 To 3 : r.ReadDouble() : Next
                r.ReadUInt32()
                Do While r.ReadByte() <> 0 : Loop
                Dim pts = CLng(r.ReadUInt64())
                r.BaseStream.Seek(pts * 24, SeekOrigin.Current)
                ' second row of the rotation: where "down in the picture" points in the world
                s -= New V3(2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x))
            Next
        End Using
        Return If(s.Length() < 1.0E-9, New V3(0, -1, 0), s.Unit())
    End Function
End Module
