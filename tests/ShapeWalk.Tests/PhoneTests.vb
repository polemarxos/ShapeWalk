Imports System.IO
Imports Xunit

''' <summary>What a phone sent becomes a model with the right choices.</summary>
<Collection("one after the other")>
Public Class PhoneTests
    Implements IDisposable

    Private ReadOnly _old As String = Paths.BaseDir
    Private ReadOnly _dir As String = Path.Combine(Path.GetTempPath(), "sw-" & Guid.NewGuid().ToString("N"))

    Public Sub New()
        Directory.CreateDirectory(_dir)
        Paths.BaseDir = _dir
    End Sub
    Public Sub Dispose() Implements IDisposable.Dispose
        Paths.BaseDir = _old
        Directory.Delete(_dir, True)
    End Sub

    Private Function Scan(name As String, json As String, ParamArray files As String()) As String
        Dim d = Path.Combine(Phone.Inbox.Folder, name)
        Directory.CreateDirectory(d)
        For Each f In files : File.WriteAllText(Path.Combine(d, f), f) : Next
        If json IsNot Nothing Then File.WriteAllText(Path.Combine(d, "scan.json"), json)
        Return d
    End Function

    <Fact>
    Public Sub PhotosBecomeAModel()
        Dim d = Scan("Βάζο", "{""v"":1,""name"":""Βάζο"",""subject"":""object"",""turntable"":true}", "0002.jpg", "0001.jpg", "x.exe"), v As String() = Nothing
        Assert.Equal({d}, Phone.Inbox.Waiting())
        Dim p = Phone.Inbox.Take(d, New Recipe, v)
        Assert.Equal("Βάζο", p.Name)
        Assert.Equal({"0001.jpg", "0002.jpg"}, p.PhotoFiles().Select(Function(x) Path.GetFileName(x)))
        Assert.Empty(v)
        Assert.True(p.Recipe.Turntable AndAlso p.Recipe.RemoveBackground)
        Phone.Inbox.Finish(d)
        Assert.Empty(Phone.Inbox.Waiting())
    End Sub

    <Fact>
    Public Sub ColmapIsTheUsualEngine()
        Assert.Equal("classic", New Recipe().Engine)
        Assert.Equal("classic", AppSettings.Load().Recipe.Engine)
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "{""Recipe"":{""Engine"":""spirula""}}")
        Dim s = AppSettings.Load()
        Assert.Equal("classic", s.Recipe.Engine)
        s.Recipe.Engine = "spirula"          ' chosen by the user: stays
        s.Save()
        Assert.Equal("spirula", AppSettings.Load().Recipe.Engine)
    End Sub

    <Fact>
    Public Sub AVideoIsHandedOver()
        Dim v As String() = Nothing, p = Phone.Inbox.Take(Scan("Room", "{""subject"":""room""}", "video1.mp4"), New Recipe, v)
        Assert.Equal("video1.mp4", Path.GetFileName(v.Single()))
        Assert.False(p.Recipe.RemoveBackground)
        Assert.Equal("room", p.Recipe.Subject)
    End Sub

    <Fact>
    Public Sub HalfAndStrangeScansDoNoHarm()
        Dim half = Scan("half", Nothing, "0001.jpg"), odd = Scan("odd", "{""subject"":""zzz"",""turntable"":""maybe"",""name"":7", "0001.jpg"), v As String() = Nothing
        Assert.Equal({odd}, Phone.Inbox.Waiting())
        Assert.Equal("object", Phone.Inbox.Take(odd, New Recipe, v).Recipe.Subject)
        Phone.Inbox.Sweep()
        Assert.False(Directory.Exists(half))
        Assert.True(Directory.Exists(odd))
    End Sub
End Class
