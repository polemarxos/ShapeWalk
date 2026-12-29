Imports System.IO
Imports System.Threading
Imports Xunit
Imports Xunit.Abstractions

''' <summary>
''' The whole way from photos to a model with real engines. Only runs when SHAPEWALK_BASE (a folder with "tools") and
''' SHAPEWALK_PHOTOS are set; SHAPEWALK_RECIPE is for example "classic,fast,masks".
''' </summary>
<Collection("one after the other")>
Public Class EngineRun
    Private ReadOnly _o As ITestOutputHelper
    Public Sub New(o As ITestOutputHelper)
        _o = o
    End Sub

    <Fact> Public Async Function Photos_become_a_model() As Task
        Dim base = Environment.GetEnvironmentVariable("SHAPEWALK_BASE"), photos = Environment.GetEnvironmentVariable("SHAPEWALK_PHOTOS")
        If base = "" OrElse photos = "" Then Return
        Dim o = Environment.GetEnvironmentVariable("SHAPEWALK_RECIPE").Split(","c)
        Paths.BaseDir = base
        Dim p = Project.Create("run", New Recipe With {.Engine = o(0), .Quality = o(1), .RemoveBackground = o.Contains("masks"), .Turntable = o.Contains("turn")})
        If File.Exists(photos) Then
            Dim n = Await Pictures.FromVideoAsync(p, photos, 40, Nothing, CancellationToken.None)
            Assert.InRange(n, 35, 45)
        Else
            Pictures.AddPhotos(p, Directory.GetFiles(photos))
        End If
        Dim last = 0.0, b As New Builder(p, Sub(t, x)
                                                Assert.InRange(x, 0, 1)
                                                last = x
                                            End Sub, CancellationToken.None)
        Await b.BuildAsync()
        Assert.Equal(1, last)
        Dim m = MeshFiles.LoadObj(p.ModelFile)
        _o.WriteLine($"{m.FaceCount} faces, skins {m.Skins.Count}, notes: {String.Join(" | ", b.Notes)}")
        Assert.True(m.FaceCount > 1000)
        Dim black = Colours.BlackPart(p.ModelFile)
        _o.WriteLine($"black: {black:0.000}")
        Assert.True(black < 0.15)
        Dim s = MeshTools.MakeSolid(m.Clone())
        _o.WriteLine($"solid: {s.FaceCount} faces, closed {MeshTools.IsClosed(s)}, volume {s.Volume()}")
        Assert.True(MeshTools.IsClosed(s))
        MeshFiles.SaveGlb(m, Path.Combine(base, "result.glb"))
        MeshFiles.SaveStl(s, Path.Combine(base, "result.stl"), 100)
        MeshFiles.SaveGlb(s, Path.Combine(base, "solid.glb"))
    End Function
End Class
