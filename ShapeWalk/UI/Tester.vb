Imports System.IO
Imports System.Drawing
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>
''' ShapeWalk.exe --selftest [folder for results] [folder with photos] [spirula|classic|none]: uses the windows like a user would, and
''' writes selftest.txt and pictures of the windows. For the automatic build.
''' </summary>
Public Module Tester
    Private _out As String, _failed As Integer

    Private Sub Say(ok As Boolean, text As String)
        If Not ok Then _failed += 1
        File.AppendAllText(Path.Combine(_out, "selftest.txt"), If(ok, "ok    ", "FAIL  ") & text & Environment.NewLine)
    End Sub

    Public Function Run(out As String, photos As String, opts As String()) As Integer
        _out = out
        Directory.CreateDirectory(out)
        For Each look In {(True, True), (False, False)}
            Theme.Dark = look.Item1 : Lang.Greek = look.Item2
            Dim tag = If(look.Item1, "dark-el", "light-en"), real = look.Item1
            Dim s As New AppSettings
            If opts.Contains("classic") Then s.Recipe.Engine = "classic"
            s.Recipe.Quality = "fast" : s.Recipe.RemoveBackground = opts.Contains("masks")
            Using f As New MainForm(s)
                AddHandler f.Shown, Async Sub()
                                        Try
                                            Await Go(f, tag, photos, real AndAlso Not opts.Contains("none"))
                                        Catch ex As Exception
                                            Say(False, tag & ": " & ex.ToString())
                                        End Try
                                        f.Close()
                                    End Sub
                Application.Run(f)
            End Using
        Next
        Return If(_failed = 0, 0, 2)
    End Function

    Private Async Function Go(f As MainForm, tag As String, photos As String, build As Boolean) As Task
        Await Task.Delay(4000)
        Shot(f, tag & "-1-empty")
        Await f.AddFilesAsync(Directory.GetFiles(photos))
        Say(f.CurrentProject.PhotoFiles().Length >= 8, tag & " photos: " & f.CurrentProject.PhotoFiles().Length)
        Await Task.Delay(5000)
        f.ShowTab(False)
        Shot(f, tag & "-2-photos")
        Await FromPhone(f, tag, photos)
        If build Then
            Dim ok = Await f.BuildAsync()
            Say(ok, "model built")
        ElseIf Not File.Exists(f.CurrentProject.ModelFile) Then
            Return
        End If
        Await Task.Delay(5000)
        If f.Current Is Nothing Then Say(False, "the model is not open") : Return
        If build Then Say(Colours.BlackPart(f.CurrentProject.ModelFile) < 0.15, "the colours are there")
        Say(f.Current.FaceCount > 500, tag & " triangles: " & f.Current.FaceCount)
        f.ShowTab(True)
        Shot(f, tag & "-3-model")
        Await f.EditAsync(Function(m) MeshTools.DropSmall(m))
        For Each x In {("print", "t.stl"), ("print", "t.3mf"), ("game", "t.glb"), ("game", "t.obj")}
            f.Export(f.Current, x.Item1, Path.Combine(_out, x.Item2), 100)
        Next
        For Each x In {"t.stl", "t.3mf", "t.glb", "t.obj"} : Say(New FileInfo(Path.Combine(_out, x)).Length > 10000, tag & " saved " & x) : Next
        If Not f.View.Works Then Say(True, "no WebView2 here: the 3D view was not tested") : Return
        Say(f.View.LastError Is Nothing AndAlso f.View.Shown, tag & " 3D view: " & If(f.View.LastError, "shows the model"))
        Await f.View.PictureAsync(Path.Combine(_out, tag & "-3-view.png"))
        Whole(f, tag)
        Await f.VideoAsync(Path.Combine(_out, tag & ".mp4"))
        Say(File.Exists(Path.Combine(_out, tag & ".mp4")), tag & " video")
        Crowded(f, tag)
    End Function

    ''' <summary>A scan that has just arrived opens as a model of its own; then back to the first one.</summary>
    Private Async Function FromPhone(f As MainForm, tag As String, photos As String) As Task
        Dim first = f.CurrentProject, dir = Path.Combine(Phone.Inbox.Folder, "Άγαλμα " & tag)
        Directory.CreateDirectory(dir)
        For Each x In Directory.GetFiles(photos).Where(AddressOf Pictures.IsPhoto).Take(3) : File.Copy(x, Path.Combine(dir, Path.GetFileName(x))) : Next
        File.WriteAllText(Path.Combine(dir, "scan.json"), "{""v"":1,""name"":""Άγαλμα"",""subject"":""large"",""turntable"":false}")
        Await f.TakeWaitingAsync()
        Dim p = f.CurrentProject
        Say(p IsNot first AndAlso p.Recipe.Subject = "large" AndAlso p.PhotoFiles().Length = 3 AndAlso Not Directory.Exists(dir), tag & " a scan from the phone opens")
        Shot(f, tag & "-2-phone")
        If f.Link Is Nothing Then Say(Not OperatingSystem.IsWindows() OrElse Environment.GetEnvironmentVariable("WINEPREFIX") IsNot Nothing, "the connection with the phone did not start") : f.Use(first) : Await f.LoadModelAsync() : Return
        Using d As New PhoneDialog(f.Link)
            d.StartPosition = FormStartPosition.Manual
            d.Show(f)
            Await Task.Delay(500)
            Shot(d, tag & "-2-ask")
            d.Turn(PhonePage.GetApp)
            Await Task.Delay(200)
            Shot(d, tag & "-2-get")
            Say(Not f.Link.Node.Visible, tag & " no connection while getting the app")
            d.Turn(PhonePage.Connect)
            Await Task.Delay(500)
            Shot(d, tag & "-2-qr")
            Say(f.Link.Node.Visible, tag & " the phone can connect")
        End Using
        f.Use(first)
        Await f.LoadModelAsync()
        f.ShowUpdate("9.9.9")
        Shot(f, tag & "-2-update")
        f.HideUpdate()
    End Function

    ''' <summary>DrawToBitmap leaves the 3D view empty: its own picture goes in its place.</summary>
    Private Sub Whole(f As MainForm, tag As String)
        f.Refresh()
        Using b As New Bitmap(f.Width, f.Height), g = Graphics.FromImage(b), v = Image.FromFile(Path.Combine(_out, tag & "-3-view.png"))
            f.DrawToBitmap(b, New Rectangle(0, 0, b.Width, b.Height))
            Dim at = f.View.PointToScreen(Point.Empty)
            g.DrawImage(v, New Rectangle(at.X - f.Left, at.Y - f.Top, f.View.Width, f.View.Height))
            b.Save(Path.Combine(_out, tag & "-4-whole.png"))
        End Using
    End Sub

    Private Sub Shot(f As Form, name As String)
        f.Refresh()
        Using b As New Bitmap(f.Width, f.Height)
            f.DrawToBitmap(b, New Rectangle(0, 0, b.Width, b.Height))
            b.Save(Path.Combine(_out, name & ".png"))
        End Using
        Crowded(f, name)
    End Sub

    ''' <summary>Texts that do not fit and controls on top of each other.</summary>
    Private Sub Crowded(f As Control, name As String)
        For Each c As Control In f.Controls
            If Not c.Visible Then Continue For
            If TypeOf c Is Btn AndAlso c.Text <> "" Then
                Dim b = DirectCast(c, Btn), need = TextWidth(c.Text, c.Font) + If(b.IconName Is Nothing, 0, Dip(b.IconSize) + Dip(8)) + If(b.ShowArrow, Dip(38), Dip(12))
                If need > c.Width Then Say(False, $"{name}: text cut off: {c.Text}")
            ElseIf TypeOf c Is Label AndAlso c.Text <> "" Then
                Dim h = TextRenderer.MeasureText(c.Text, c.Font, New Size(c.Width, 9999), TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix).Height
                If h > c.Height + 2 Then Say(False, $"{name}: text too high ({h} > {c.Height}): {c.Text}")
            End If
            Crowded(c, name)
        Next
    End Sub
End Module
