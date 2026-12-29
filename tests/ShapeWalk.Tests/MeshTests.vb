Imports System.IO
Imports System.IO.Compression
Imports ImageMagick
Imports Xunit

<Collection("one after the other")>
Public Class MeshTests
    Private Shared Function Dir() As String
        Dim d = Path.Combine(Path.GetTempPath(), "sw-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(d)
        Return d
    End Function

    ''' <summary>A ball around (0, 0, 0), with a picture when asked.</summary>
    Friend Shared Function Ball(Optional n As Integer = 24, Optional picture As Boolean = False, Optional r As Double = 1) As Mesh
        Dim m As New Mesh
        Dim at = Function(i As Integer, j As Integer) As V3
                     Dim a = Math.PI * i / n, b = 2 * Math.PI * (j Mod (2 * n)) / (2 * n)
                     Return New V3(r * Math.Sin(a) * Math.Cos(b), r * Math.Cos(a), r * Math.Sin(a) * Math.Sin(b))
                 End Function
        Dim add = Sub(q As (Integer, Integer)())
                      For Each c In q
                          m.F.Add(m.P.Count) : m.P.Add(at(c.Item1, c.Item2))
                          If picture Then m.Uv.Add(CSng(c.Item2 / (2 * n))) : m.Uv.Add(CSng(1 - c.Item1 / n))
                      Next
                      If picture Then m.Skin.Add(0)
                  End Sub
        For i = 0 To n - 1
            For j = 0 To 2 * n - 1
                If i > 0 Then add({(i, j), (i, j + 1), (i + 1, j)})
                If i < n - 1 Then add({(i + 1, j), (i, j + 1), (i + 1, j + 1)})
            Next
        Next
        If picture Then
            Using p As New MagickImage(MagickColors.Red, 64, 64) : m.Skins.Add(New Skin With {.Data = p.ToByteArray(MagickFormat.Png), .IsPng = True}) : End Using
        End If
        ' the poles are not exactly one point: sin(pi) is not exactly 0
        For i = 0 To m.P.Count - 1 : m.P(i) = New V3(Math.Round(m.P(i).X, 9), Math.Round(m.P(i).Y, 9), Math.Round(m.P(i).Z, 9)) : Next
        Return m.Weld()
    End Function

    <Fact> Public Sub Ball_is_closed_and_the_right_way_out()
        Dim m = Ball()
        Assert.True(MeshTools.IsClosed(m))
        Assert.InRange(m.Volume(), 4.0, 4.19)
    End Sub

    <Fact> Public Sub Cut_and_close_gives_half_a_ball()
        Dim m = Ball(24, True)
        Dim h = MeshTools.Cut(m, New V3(0.2, 1, 0.1), 0.013)
        Assert.False(MeshTools.IsClosed(h))
        Assert.Single(MeshTools.Holes(h))
        Assert.Equal(1, MeshTools.FillHoles(h))
        Assert.True(MeshTools.IsClosed(h))
        Assert.InRange(h.Volume(), 1.9, 2.1)
        Assert.Equal(h.FaceCount * 6, h.Uv.Count)
        Assert.Equal(h.FaceCount, h.Skin.Count)
        Assert.Equal(2, h.Skins.Count)
    End Sub

    <Fact> Public Sub Cut_exactly_through_points()
        Dim h = MeshTools.Cut(Ball(), New V3(0, 1, 0), 0)
        MeshTools.FillHoles(h)
        Assert.True(MeshTools.IsClosed(h))
        Assert.InRange(h.Volume(), 1.98, 2.1)
    End Sub

    <Fact> Public Sub Box_keeps_the_inside()
        Dim b = MeshTools.Box(Ball(), New V3(-0.5, -0.5, -0.5), New V3(0.5, 2, 0.5))
        Dim lo, hi As V3
        b.Bounds(lo, hi)
        Assert.InRange(hi.X, 0.4, 0.5000001) : Assert.InRange(hi.Y, 0.99, 1.0001)
        Dim s = MeshTools.MakeSolid(b)
        Assert.True(MeshTools.IsClosed(s))
        Assert.True(s.Volume() > 0)
    End Sub

    <Fact> Public Sub Many_random_holes_are_closed()
        For seed = 1 To 25
            Dim rnd As New Random(seed), m = Ball(20)
            Dim gone = Enumerable.Range(0, m.FaceCount).Where(Function(i) rnd.NextDouble() < 0.12).ToHashSet()
            Dim s = MeshTools.MakeSolid(m.Keep(Function(f) Not gone.Contains(f)))
            Assert.True(MeshTools.IsClosed(s), "seed " & seed)
            Assert.InRange(s.Volume(), 3.7, 4.25)
        Next
    End Sub

    <Fact> Public Sub Long_ragged_outline_is_fast_and_exact()
        ' a star with 8000 teeth: every second corner points inwards
        Dim n = 16000, rnd As New Random(7), area = 0.0
        Dim xy = Enumerable.Range(0, n).Select(Function(i)
                                                   Dim r = If(i Mod 2 = 0, 1.0, 0.9 + rnd.NextDouble() * 0.05), a = 2 * Math.PI * i / n
                                                   Return (X:=r * Math.Cos(a), Y:=r * Math.Sin(a))
                                               End Function).ToArray()
        For i = 0 To n - 1 : area += (xy(i).X * xy((i + 1) Mod n).Y - xy((i + 1) Mod n).X * xy(i).Y) / 2 : Next
        Dim clock = Diagnostics.Stopwatch.StartNew()
        Dim t = MeshTools.Ears(xy)
        Assert.Equal(n - 2, t.Count)
        Assert.Equal(area, t.Sum(Function(q) Math.Abs((xy(q.B).X - xy(q.A).X) * (xy(q.C).Y - xy(q.A).Y) - (xy(q.B).Y - xy(q.A).Y) * (xy(q.C).X - xy(q.A).X)) / 2), 6)
        Assert.True(clock.Elapsed.TotalSeconds < 20, clock.Elapsed.ToString())
    End Sub

    ''' <summary>A model that a real engine made: SHAPEWALK_MODEL = its .obj</summary>
    <Fact> Public Sub Real_model_becomes_solid()
        Dim f = Environment.GetEnvironmentVariable("SHAPEWALK_MODEL")
        If f = "" Then Return
        Dim clock = Diagnostics.Stopwatch.StartNew(), m = MeshFiles.LoadObj(f).Weld()
        Console.WriteLine($"black {Colours.BlackPart(f):0.000}")
        MeshFiles.PaintPoints(m)
        Console.WriteLine($"{m.FaceCount} faces, holes {String.Join(",", MeshTools.Holes(m).Select(Function(h) h.Count).OrderByDescending(Function(x) x).Take(8))} {clock.Elapsed.TotalSeconds:0.0} s")
        MeshFiles.SaveGlb(m, f & ".glb")
        Dim s = MeshTools.MakeSolid(m)
        Console.WriteLine($"solid {MeshTools.IsClosed(s)} volume {s.Volume()} {clock.Elapsed.TotalSeconds:0.0} s")
        MeshFiles.SaveGlb(s, f & ".solid.glb")
        Assert.True(MeshTools.IsClosed(s))
    End Sub

    <Fact> Public Sub Inside_out_is_turned()
        Dim m = Ball()
        For i = 0 To m.FaceCount - 1
            Dim t = m.F(i * 3) : m.F(i * 3) = m.F(i * 3 + 1) : m.F(i * 3 + 1) = t
        Next
        Assert.True(m.Volume() < 0)
        Assert.True(MeshTools.MakeSolid(m).Volume() > 0)
    End Sub

    <Fact> Public Sub Small_pieces_go()
        Dim m = Ball(16), s = Ball(4, False, 0.1), n = m.P.Count, f = m.FaceCount
        m.P.AddRange(s.P.Select(Function(p) p + New V3(3, 0, 0)))
        m.F.AddRange(s.F.Select(Function(i) i + n))
        Assert.Equal(f, MeshTools.DropSmall(m).FaceCount)
        Assert.Equal(m.FaceCount, MeshTools.DropSmall(m, 0.001).FaceCount)
    End Sub

    <Fact> Public Sub Floor_from_three_points()
        Dim m = Ball(), n = New V3(1, 2, -0.5).Unit()
        ' three points on a plane that touches the ball from below
        Dim ax = V3.Cross(n, New V3(1, 0, 0)).Unit(), ay = V3.Cross(n, ax), o = n * -1.0
        MeshTools.SetFloor(m, o, o + ax, o + ay)
        Dim lo, hi As V3
        m.Bounds(lo, hi)
        Assert.InRange(lo.Y, -0.001, 0.01) : Assert.InRange(hi.Y, 1.98, 2.001)
        Assert.Throws(Of ArgumentException)(Sub() MeshTools.SetFloor(m, New V3, New V3(1, 0, 0), New V3(2, 0, 0)))
    End Sub

    <Fact> Public Sub Smooth_keeps_the_size()
        Dim m = Ball(), rnd As New Random(3)
        For i = 0 To m.P.Count - 1 : m.P(i) *= 1 + (rnd.NextDouble() - 0.5) * 0.06 : Next
        Dim rough = m.P.Select(Function(p) Math.Abs(p.Length() - 1)).Average()
        MeshTools.Smooth(m, 5)
        Assert.True(m.P.Select(Function(p) Math.Abs(p.Length() - 1)).Average() < rough * 0.6)
        Assert.InRange(m.Volume(), 3.9, 4.25)
    End Sub

    <Fact> Public Sub Obj_there_and_back()
        Dim d = Dir(), m = Ball(8, True), f = Path.Combine(d, "my model.obj")
        MeshFiles.SaveObj(m, f)
        Dim r = MeshFiles.LoadObj(f)
        Assert.Equal(m.FaceCount, r.FaceCount)
        Assert.Equal(m.Skins(0).Data, r.Skins(0).Data)
        Assert.Equal(m.Uv(7), r.Uv(7), 5)
        Assert.True(MeshTools.IsClosed(r.Weld()))
        MeshFiles.PaintPoints(r)
        Assert.Equal(255, r.Colors(0)) : Assert.Equal(0, r.Colors(1))
    End Sub

    ''' <summary>Files for programs that check them; see tests/check_files.py.</summary>
    <Fact> Public Sub All_formats_are_written()
        Dim d = If(Environment.GetEnvironmentVariable("SHAPEWALK_OUT"), Dir()), m = Ball(12, True)
        Directory.CreateDirectory(d)
        m = MeshTools.Cut(m, New V3(0, 1, 0), -0.5)
        MeshFiles.PaintPoints(m)
        MeshTools.FillHoles(m)
        MeshFiles.SaveGlb(m, Path.Combine(d, "t.glb"), 0.05) : MeshFiles.SaveStl(m, Path.Combine(d, "t.stl"), 50) : MeshFiles.Save3mf(m, Path.Combine(d, "t.3mf"), 50)
        MeshFiles.SavePly(m, Path.Combine(d, "t.ply")) : MeshFiles.SaveObj(m, Path.Combine(d, "t.obj"))
        Assert.Equal(84 + 50 * m.FaceCount, New FileInfo(Path.Combine(d, "t.stl")).Length)
        Using z = ZipFile.OpenRead(Path.Combine(d, "t.3mf")) : Assert.Equal(3, z.Entries.Count) : End Using
    End Sub

    <Theory, InlineData("Matching block [3/12]", 0.25), InlineData("step  15000/30000 (50%)  splats 10", 0.5), InlineData("Estimated depth-maps 41 (45.50%, 2m)", 0.455), InlineData("no numbers", -1.0), InlineData("mean 2.5 px 9/4", -1.0)>
    Public Sub Progress_is_read(line As String, x As Double)
        Assert.Equal(x, Builder.ReadProgress(line), 3)
    End Sub

    <Fact> Public Sub Blurry_photos_are_found()
        Dim d = Dir(), notes As New List(Of PhotoNote)
        For i = 0 To 7
            Using p As New MagickImage(MagickColors.Gray, 400, 300)
                p.AddNoise(NoiseType.Gaussian, 3)
                If i = 5 Then p.Blur(0, 4)
                notes.Add(New PhotoNote With {.File = i.ToString(), .Sharpness = Pictures.Sharpness(Pixels.From(p, 960))})
            End Using
        Next
        Pictures.MarkBlurry(notes)
        Assert.Equal("5", String.Join(",", notes.Where(Function(n) n.Blurry).Select(Function(n) n.File)))
    End Sub

    <Fact> Public Sub Photos_lose_the_place_but_keep_the_lens()
        Paths.BaseDir = Dir()
        Dim src = Path.Combine(Paths.BaseDir, "a.jpg")
        Using p As New MagickImage(MagickColors.Blue, 3000, 2000)
            Dim e As New ExifProfile
            e.SetValue(ExifTag.FocalLengthIn35mmFilm, CUShort(24)) : e.SetValue(ExifTag.Model, "Phone") : e.SetValue(ExifTag.GPSLatitude, {New Rational(38), New Rational(1), New Rational(2)}) : e.SetValue(ExifTag.Orientation, CUShort(6))
            p.SetProfile(e)
            p.Orientation = Orientation.RightTop
            p.Write(src)
        End Using
        Dim pr = Project.Create("x:y", New Recipe)
        Assert.Equal(1, Pictures.AddPhotos(pr, {src})) : Assert.Equal(0, Pictures.AddPhotos(pr, {src}))
        Assert.True(Pictures.Prepare(pr, pr.PhotoFiles(), Nothing, Nothing))
        Using p As New MagickImage(Path.Combine(pr.Work, "images", "0001.jpg"))
            Assert.Equal(2400UI, p.Height) : Assert.Equal(1600UI, p.Width)
            Dim e = p.GetExifProfile()
            Assert.Equal(CUShort(24), e.GetValue(ExifTag.FocalLengthIn35mmFilm).Value)
            Assert.Null(e.GetValue(ExifTag.GPSLatitude))
        End Using
        Assert.Equal("x_y", Project.Open(pr.Dir).Name)
    End Sub
End Class

Public Class LatinTests
    <Fact> Public Sub Greek_paths_are_refused_with_a_reason()
        Assert.True(Latin.IsLatin("C:\Shape Walk\tools"))
        Assert.Equal("/a b/c", Latin.Folder("/a b/c"))
        If Not OperatingSystem.IsWindows() Then Assert.Throws(Of IOException)(Sub() Latin.Folder("/α/c"))
    End Sub
End Class
