Imports System.Drawing
Imports System.IO
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

Public Class MainForm
    Inherits Form

    Private ReadOnly _set As AppSettings
    Private _p As Project
    Private _mesh As Mesh
    Private ReadOnly _undo As New Stack(Of (M As Mesh, Mm As Double))
    Private _job As CancellationTokenSource
    Private _busy As Boolean, _viewOk As Boolean, _waitFor As String
    Public Property Rebuild As Boolean

    Private ReadOnly _top As New Panel, _left As New Panel, _right As New Panel, _main As New Panel
    Private ReadOnly _name As New Btn With {.ShowArrow = True}
    Private ReadOnly _tabPhotos, _tabModel As Btn
    Friend ReadOnly Grid As New PhotoGrid
    Friend ReadOnly View As New ModelView
    Private ReadOnly _subject As New Choice, _engine As New Choice, _goal As New Choice, _quality As New Choice, _look As New Choice
    Private ReadOnly _bg As New Switch, _turn As New Switch
    Private ReadOnly _count As New Label, _engineNote As New Label, _status As New Label, _solid As New Label
    Private ReadOnly _build As Btn, _cancel As Btn, _blurry As Btn, _undoBtn As Btn, _apply As Btn, _dropCut As Btn, _splatBtn As Btn
    Private ReadOnly _bar As New Bar
    Private _goalRow As Panel
    Private _update As Btn, _info As UpdateInfo
    Private _link As PhoneLink
    Friend ReadOnly Property Link As PhoneLink
        Get
            Return _link
        End Get
    End Property
    Private ReadOnly _edit As New List(Of Control)

    Public Sub New(settings As AppSettings)
        _set = settings
        AutoScaleMode = AutoScaleMode.None
        Text = "ShapeWalk"
        Icon = Theme.AppIcon()
        Font = Theme.F(9.5F)
        BackColor = Theme.Back : ForeColor = Theme.Ink
        AllowDrop = True
        MinimumSize = New Size(Dip(1060), Dip(720))
        ClientSize = New Size(If(settings.WindowW > 0, settings.WindowW, Dip(1320)), If(settings.WindowH > 0, settings.WindowH, Dip(820)))
        StartPosition = FormStartPosition.CenterScreen
        If settings.Maximized Then WindowState = FormWindowState.Maximized

        ' ---------- top ----------
        _top.BackColor = Theme.Panel
        AddHandler _top.Paint, Sub(s, e)
                                   Using l = Theme.Logo(Dip(30)) : e.Graphics.DrawImage(l, Dip(16), Dip(13)) : End Using
                                   Theme.Text(e.Graphics, "ShapeWalk", Theme.F(13, True), New Rectangle(Dip(54), 0, Dip(130), _top.Height), Theme.Ink, LeftText)
                                   Using p As New Pen(Theme.Line) : e.Graphics.DrawLine(p, 0, _top.Height - 1, _top.Width, _top.Height - 1) : End Using
                               End Sub
        _name.Location = New Point(Dip(190), Dip(10)) : _name.IconName = "cube"
        AddHandler _name.Click, Sub() ProjectMenu()
        _tabPhotos = New Btn(Lang.T("Φωτογραφίες", "Photos"), "photos") : _tabModel = New Btn(Lang.T("Μοντέλο 3D", "3D model"), "cube")
        AddHandler _tabPhotos.Click, Sub() ShowTab(False)
        AddHandler _tabModel.Click, Sub() ShowTab(True)
        Dim gear As New Btn("", "gear") With {.Tag = "gear", .AccessibleName = Lang.T("Ρυθμίσεις", "Settings")}
        AddHandler gear.Click, Sub() SettingsMenu(gear)
        _update = New Btn(Lang.T("Ενημέρωση", "Update"), "export", Look.Primary) With {.Visible = False}
        AddHandler _update.Click, Async Sub() Await UpdateNow()
        _top.Controls.AddRange({_name, _tabPhotos, _tabModel, _update, gear})

        ' ---------- left ----------
        _left.BackColor = Theme.Panel : _left.AutoScroll = True
        Dim w = Dip(318), y = 0
        Dim card = Function(title As String, icon As String) New StepCard(title, icon, w, False)
        Dim put = Sub(host As Panel, c As StepCard)
                      c.Top = If(host.Controls.Count = 0, 0, host.Controls.Cast(Of Control).Max(Function(q) q.Bottom))
                      host.Controls.Add(c)
                  End Sub

        Dim c1 = card(Lang.T("Φωτογραφίες", "Photos"), "photos")
        Dim two As New Panel
        Dim addP As New Btn(Lang.T("Προσθήκη", "Add photos"), "plus"), addV As New Btn(Lang.T("Από βίντεο", "From a video"), "video")
        AddHandler addP.Click, Sub() PickPhotos()
        AddHandler addV.Click, Sub() PickVideo()
        two.Controls.Add(addP) : two.Controls.Add(addV)
        AddHandler two.Resize, Sub()
                                   addP.SetBounds(0, 0, (two.Width - Dip(8)) \ 2, Dip(36)) : addV.SetBounds(addP.Right + Dip(8), 0, two.Width - addP.Width - Dip(8), Dip(36))
                               End Sub
        c1.AddRow(two, 36)
        Dim phoneBtn As New Btn(Lang.T("Από το κινητό", "From the phone"), "phone")
        AddHandler phoneBtn.Click, Sub()
                                       If _link Is Nothing Then Return
                                       Using d As New PhoneDialog(_link) : d.ShowDialog(Me) : End Using
                                   End Sub
        c1.AddRow(phoneBtn, 36)
        Muted(_count) : c1.AddRow(_count, 38)
        _blurry = New Btn(Lang.T("Αφαίρεση κουνημένων", "Remove blurry ones"), "eraser") With {.Visible = False}
        AddHandler _blurry.Click, Sub()
                                      For Each f In Grid.Blurry : File.Delete(f) : Next
                                      ShowPhotos()
                                  End Sub
        c1.AddRow(_blurry, 34)
        put(_left, c1)

        Dim c2 = card(Lang.T("Τι φωτογράφισες", "What you photographed"), "cube")
        For Each x In {("object", Lang.T("Μικρό αντικείμενο", "Small object")), ("large", Lang.T("Μεγάλο αντικείμενο", "Large object")), ("person", Lang.T("Άνθρωπος", "Person")), ("room", Lang.T("Δωμάτιο ή κτίριο", "Room or building"))} : _subject.Add(x.Item1, x.Item2) : Next
        c2.AddRow(_subject, 36)
        c2.AddRow(Row(Lang.T("Αφαίρεση φόντου και τραπεζιού", "Remove background and table"), _bg), 30)
        c2.AddRow(Row(Lang.T("Γύριζε το αντικείμενο, όχι εγώ", "The object turned, not me"), _turn), 30)
        put(_left, c2)

        Dim c3 = card(Lang.T("Πώς θα φτιαχτεί", "How to build it"), "magic")
        _engine.Add("classic", "COLMAP + OpenMVS") : _engine.Add("spirula", "Spirula Studio")
        c3.AddRow(_engine, 36)
        Muted(_engineNote) : c3.AddRow(_engineNote, 54)
        _goal.Add("shape", Lang.T("Για εκτύπωση και παιχνίδια", "For printing and games")) : _goal.Add("look", Lang.T("Η πιο ρεαλιστική εικόνα", "The most realistic look"))
        _goalRow = New Panel : _goal.Dock = DockStyle.Fill : _goalRow.Controls.Add(_goal)
        c3.AddRow(_goalRow, 36)
        _quality.Add("fast", Lang.T("Γρήγορη δοκιμή", "Quick try")) : _quality.Add("normal", Lang.T("Κανονική ποιότητα", "Normal quality")) : _quality.Add("high", Lang.T("Υψηλή ποιότητα (αργή)", "High quality (slow)"))
        c3.AddRow(_quality, 36)
        put(_left, c3)

        Dim c4 = card(Lang.T("Μοντέλο", "Model"), "tone")
        _build = New Btn(Lang.T("Δημιουργία μοντέλου", "Build the model"), "cube", Look.Primary)
        AddHandler _build.Click, Async Sub() Await BuildAsync()
        c4.AddRow(_build, 42)
        c4.AddRow(_bar, 8)
        Muted(_status) : c4.AddRow(_status, 40)
        _cancel = New Btn(Lang.T("Διακοπή", "Stop"), "close") With {.Visible = False}
        AddHandler _cancel.Click, Sub() _job?.Cancel()
        c4.AddRow(_cancel, 34)
        put(_left, c4)

        ' ---------- right ----------
        _right.BackColor = Theme.Panel : _right.AutoScroll = True
        w = Dip(276)
        Dim r1 = card(Lang.T("Προβολή", "View"), "zoom")
        _look.Add("photo", Lang.T("Με χρώματα", "With colours")) : _look.Add("shape", Lang.T("Μόνο σχήμα", "Shape only")) : _look.Add("wire", Lang.T("Πλέγμα", "Mesh")) : _look.Add("splat", Lang.T("Ρεαλιστικό", "Realistic"))
        AddHandler _look.Changed, Sub()
                                      If _look.Value = "splat" AndAlso Not File.Exists(_p.SplatFile) Then
                                          _look.Value = "photo"
                                          MsgDialog.Info(Me, Lang.T("Δεν υπάρχει ρεαλιστική εικόνα", "There is no realistic view"), Lang.T("Τη φτιάχνει μόνο το Spirula Studio.", "Only Spirula Studio makes it."))
                                      End If
                                      View.Send(New JsonObject From {{"cmd", "look"}, {"look", _look.Value}})
                                  End Sub
        r1.AddRow(_look, 36)
        Dim fit As New Btn(Lang.T("Ολόκληρο στην οθόνη", "Fit in the window"), "fit")
        AddHandler fit.Click, Sub() View.Send(New JsonObject From {{"cmd", "frame"}})
        r1.AddRow(fit, 34)
        put(_right, r1)

        Dim r2 = card(Lang.T("Διόρθωση", "Fix"), "crop")
        r2.AddRow(Tool_(Lang.T("Ορισμός δαπέδου", "Set the floor"), "floor", Sub() View.Mode("floor", Lang.T("Κάνε κλικ σε 3 σημεία εκεί που πατάει το αντικείμενο", "Click 3 points where the object stands"))), 34)
        r2.AddRow(Tool_(Lang.T("Κόψιμο με κουτί", "Cut with a box"), "crop", Sub()
                                                                                     View.Mode("box", Lang.T("Σύρε τα μπλε σημεία. Ό,τι μείνει έξω κόβεται.", "Drag the blue points. What stays outside is cut."))
                                                                                     CutMode(True)
                                                                                 End Sub), 34)
        Dim cutRow As New Panel
        _apply = New Btn(Lang.T("Κόψε", "Cut"), "check", Look.Primary) : _dropCut = New Btn(Lang.T("Άκυρο", "Cancel"))
        AddHandler _apply.Click, Sub() View.Send(New JsonObject From {{"cmd", "box"}})
        AddHandler _dropCut.Click, Sub()
                                       CutMode(False)
                                       View.Mode("view")
                                   End Sub
        cutRow.Controls.Add(_apply) : cutRow.Controls.Add(_dropCut)
        AddHandler cutRow.Resize, Sub()
                                      _apply.SetBounds(0, 0, (cutRow.Width - Dip(8)) \ 2, Dip(34)) : _dropCut.SetBounds(_apply.Right + Dip(8), 0, cutRow.Width - _apply.Width - Dip(8), Dip(34))
                                  End Sub
        r2.AddRow(cutRow, 34)
        r2.AddRow(Tool_(Lang.T("Μόνο το μεγάλο κομμάτι", "Keep the largest piece"), "eraser", Async Sub() Await EditAsync(Function(m) MeshTools.DropSmall(m))), 34)
        r2.AddRow(Tool_(Lang.T("Κλείσιμο τρυπών", "Close holes"), "patch", Async Sub() Await EditAsync(Function(m)
                                                                                                                        MeshTools.FillHoles(m)
                                                                                                                        Return m
                                                                                                                    End Function)), 34)
        r2.AddRow(Tool_(Lang.T("Λείανση", "Smooth"), "drop", Async Sub() Await EditAsync(Function(m)
                                                                                                          MeshTools.Smooth(m, 3)
                                                                                                          Return m
                                                                                                      End Function)), 34)
        Dim ur As New Panel
        _undoBtn = Tool_(Lang.T("Αναίρεση", "Undo"), "undo", Sub() Undo())
        Dim again = Tool_(Lang.T("Αρχικό", "Original"), "reset", Async Sub() Await StartAgainAsync())
        ur.Controls.Add(_undoBtn) : ur.Controls.Add(again)
        AddHandler ur.Resize, Sub()
                                  _undoBtn.SetBounds(0, 0, Dip(110), Dip(34)) : again.SetBounds(_undoBtn.Right + Dip(8), 0, ur.Width - _undoBtn.Width - Dip(8), Dip(34))
                              End Sub
        r2.AddRow(ur, 34)
        put(_right, r2)

        Dim r3 = card(Lang.T("Πραγματικό μέγεθος", "Real size"), "ruler")
        r3.AddRow(Tool_(Lang.T("Μέτρησε μια απόσταση", "Measure a distance"), "ruler", Sub() View.Mode("measure", Lang.T("Κάνε κλικ σε 2 σημεία που ξέρεις πόσο απέχουν", "Click 2 points whose distance you know"))), 34)
        put(_right, r3)

        Dim r4 = card(Lang.T("Αποθήκευση", "Save"), "export")
        r4.AddRow(Tool_(Lang.T("Για 3D εκτύπωση (3MF, STL)", "For 3D printing (3MF, STL)"), "printer", Async Sub() Await SaveAsync("print")), 34)
        r4.AddRow(Tool_(Lang.T("Για παιχνίδια (GLB, OBJ)", "For games (GLB, OBJ)"), "cube", Async Sub() Await SaveAsync("game")), 34)
        r4.AddRow(Tool_(Lang.T("Βίντεο που γυρίζει (MP4)", "Spinning video (MP4)"), "video", Async Sub() Await SaveVideoAsync()), 34)
        _splatBtn = Tool_(Lang.T("Ρεαλιστικό (PLY)", "Realistic (PLY)"), "magic", Async Sub() Await SaveAsync("splat"))
        r4.AddRow(_splatBtn, 34)
        Muted(_solid) : r4.AddRow(_solid, 40)
        put(_right, r4)

        Controls.AddRange({_main, _left, _right, _top})
        _main.Controls.Add(Grid) : _main.Controls.Add(View)
        AddHandler Grid.EmptyClicked, Sub() PickPhotos()
        AddHandler Grid.RemoveClicked, Sub(f)
                                           If _busy Then Return
                                           File.Delete(f)
                                           ShowPhotos()
                                       End Sub
        AddHandler Grid.Checked, Sub(n)
                                     _blurry.Visible = n > 0
                                     If n = 0 Then Return
                                     _blurry.Text = Lang.T($"Αφαίρεση κουνημένων ({n})", $"Remove blurry ones ({n})")
                                     _blurry.Invalidate()
                                 End Sub
        AddHandler View.Message, AddressOf FromView
        AddHandler _subject.Changed, Sub()
                                         _bg.IsOn = _subject.Value <> "room" AndAlso _subject.Value <> "large"
                                         ReadRecipe()
                                     End Sub
        AddHandler _engine.Changed, Sub() ReadRecipe()
        AddHandler _goal.Changed, Sub() ReadRecipe()
        AddHandler _quality.Changed, Sub() ReadRecipe()
        AddHandler _bg.Toggled, Sub() ReadRecipe()
        AddHandler _turn.Toggled, Sub() ReadRecipe()
        CutMode(False)
        OpenFirst()
        ShowTab(File.Exists(_p.ModelFile))
    End Sub

    Private Shared Sub Muted(l As Label)
        l.AutoSize = False : l.UseMnemonic = False : l.ForeColor = Theme.Dim_ : l.Font = Theme.F(8.8F)
    End Sub

    Private Function Tool_(text As String, icon As String, act As Action) As Btn
        Dim b As New Btn(text, icon)
        AddHandler b.Click, Sub() act()
        _edit.Add(b)
        Return b
    End Function

    Private Shared Function Row(text As String, s As Switch) As Panel
        Dim p As New Panel, l As New Label With {.Text = text, .AutoSize = False, .UseMnemonic = False, .TextAlign = ContentAlignment.MiddleLeft, .Font = Theme.F(9.2F)}
        s.AccessibleName = text
        p.Controls.Add(l) : p.Controls.Add(s)
        AddHandler p.Resize, Sub()
                                 s.Location = New Point(p.Width - s.Width, (p.Height - s.Height) \ 2)
                                 l.SetBounds(0, 0, s.Left - Dip(6), p.Height)
                             End Sub
        Return p
    End Function

    ' ---------- window ----------

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        MyBase.OnLayout(e)
        If _main Is Nothing OrElse Grid Is Nothing Then Return
        Dim w = ClientSize.Width, h = ClientSize.Height, t = Dip(56), l = Dip(336), r = If(_right.Visible, Dip(294), 0)
        _top.SetBounds(0, 0, w, t)
        _left.SetBounds(0, t, l, h - t)
        _right.SetBounds(w - r, t, Dip(294), h - t)
        _main.SetBounds(l, t, w - l - r, h - t)
        Grid.Bounds = _main.ClientRectangle : View.Bounds = _main.ClientRectangle
        Dim x = w - Dip(16)
        Dim gear = _top.Controls.Cast(Of Control).FirstOrDefault(Function(c) TypeOf c.Tag Is String)
        If gear Is Nothing Then Return
        gear.Location = New Point(x - gear.Width, Dip(10))
        If _update.Visible Then _update.Location = New Point(gear.Left - Dip(8) - _update.Width, Dip(10)) : gear = _update
        _tabModel.Location = New Point(gear.Left - Dip(16) - _tabModel.Width, Dip(10))
        _tabPhotos.Location = New Point(_tabModel.Left - Dip(6) - _tabPhotos.Width, Dip(10))
        If _name.Right > _tabPhotos.Left - Dip(16) Then _name.Width = Math.Max(Dip(80), _tabPhotos.Left - Dip(16) - _name.Left)
    End Sub

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        Theme.TitleBar(Me) : Theme.Native(_left) : Theme.Native(_right) : Theme.Native(Grid)
    End Sub

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        Try
            _link = New PhoneLink(Me, If(Program.SelfTest Is Nothing, Phone.Node.DefaultPort, 47030))
            AddHandler _link.Progress, AddressOf FromPhone
        Catch ex As Exception
            Log.Write("The connection with the phone did not start", ex)
        End Try
        _viewOk = Await View.StartAsync()
        If IsDisposed Then Return
        If Not _viewOk Then
            If Program.SelfTest Is Nothing Then MsgDialog.Fail(Me, Lang.T("Η προβολή 3D δεν άνοιξε", "The 3D view did not open"), Lang.T("Λείπει το WebView2 των Windows. Υπάρχει ήδη στα Windows 11, και στα Windows 10 έρχεται με το Microsoft Edge. Τα μοντέλα φτιάχνονται και αποθηκεύονται κανονικά.", "The WebView2 part of Windows is missing. Windows 11 already has it, and on Windows 10 it comes with Microsoft Edge. Models can still be built and saved."))
        End If
        Await LoadModelAsync()
        Await TakeWaitingAsync()
        If Program.SelfTest IsNot Nothing Then Return
        Try
            _info = Await Updater.CheckAsync()
            If _info IsNot Nothing AndAlso Not IsDisposed Then ShowUpdate(_info.Version.ToString(3))
        Catch ex As Exception
            Log.Write("Could not look for updates: " & ex.Message)
        End Try
    End Sub

    Friend Sub ShowUpdate(version As String)
        _update.Text = Lang.T("Ενημέρωση ", "Update ") & version
        _update.Fit()
        _update.Visible = True
        PerformLayout()
    End Sub

    Friend Sub HideUpdate()
        _update.Visible = False
        PerformLayout()
    End Sub

    Private Async Function UpdateNow() As Task
        If _info Is Nothing OrElse _busy Then Return
        If Not MsgDialog.Ask(Me, Lang.T("Νέα έκδοση ", "New version ") & _info.Version.ToString(3), _info.Notes, Lang.T("Ενημέρωση", "Update")) Then Return
        _update.Enabled = False
        SetBusy(True)
        Say(Lang.T("Λήψη ενημέρωσης...", "Downloading the update..."), 0)
        Try
            Await Updater.InstallAsync(_info)
            Program.RestartAfterExit = True
            Close()
        Catch ex As Exception
            _update.Enabled = True
            SetBusy(False)
            Say("", 0)
            Oops(Lang.T("Η ενημέρωση δεν έγινε", "The update failed"), ex)
        End Try
    End Function

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If _job IsNot Nothing AndAlso Not Rebuild AndAlso Program.SelfTest Is Nothing Then
            If Not MsgDialog.Ask(Me, Lang.T("Το μοντέλο φτιάχνεται ακόμα", "The model is still being built"), Lang.T("Αν κλείσεις το ShapeWalk, η δουλειά σταματά.", "If you close ShapeWalk, the work stops."), Lang.T("Κλείσιμο", "Close")) Then e.Cancel = True : Return
        End If
        _job?.Cancel()
        _link?.Dispose()
        _set.Maximized = WindowState = FormWindowState.Maximized
        If WindowState = FormWindowState.Normal Then _set.WindowW = ClientSize.Width : _set.WindowH = ClientSize.Height
        _set.Save()
        MyBase.OnFormClosing(e)
    End Sub

    Protected Overrides Sub OnDragEnter(e As DragEventArgs)
        If Not _busy AndAlso e.Data.GetDataPresent(DataFormats.FileDrop) Then e.Effect = DragDropEffects.Copy : Grid.Dropping = True : Grid.Invalidate()
        MyBase.OnDragEnter(e)
    End Sub
    Protected Overrides Sub OnDragLeave(e As EventArgs)
        Grid.Dropping = False : Grid.Invalidate()
        MyBase.OnDragLeave(e)
    End Sub
    Protected Overrides Async Sub OnDragDrop(e As DragEventArgs)
        MyBase.OnDragDrop(e)
        Grid.Dropping = False
        Await AddFilesAsync(DirectCast(e.Data.GetData(DataFormats.FileDrop), String()))
    End Sub

    Friend Sub ShowTab(model As Boolean)
        _tabPhotos.Checked = Not model : _tabModel.Checked = model
        Grid.Visible = Not model : View.Visible = model
        _right.Visible = model
        PerformLayout()
    End Sub

    Private Sub SetBusy(on_ As Boolean)
        _busy = on_
        For Each c In _left.Controls.OfType(Of StepCard)().Take(3) : c.EnableRows(Not on_) : Next
        If Not on_ Then BeginInvoke(Async Sub() Await TakeWaitingAsync())
        _build.Enabled = Not on_ : _name.Enabled = Not on_ : _cancel.Visible = on_ AndAlso _job IsNot Nothing
        RefreshEdit()
    End Sub

    Private Sub RefreshEdit()
        For Each b In _edit : b.Enabled = Not _busy AndAlso _mesh IsNot Nothing : Next
        _undoBtn.Enabled = _undoBtn.Enabled AndAlso _undo.Count > 0
        _splatBtn.Enabled = _splatBtn.Enabled AndAlso File.Exists(_p.SplatFile)
    End Sub

    Private Sub CutMode(on_ As Boolean)
        _apply.Enabled = on_ : _dropCut.Enabled = on_
    End Sub

    Private Sub Oops(title As String, ex As Exception)
        Log.Write(title, ex)
        If Program.SelfTest Is Nothing Then MsgDialog.Fail(Me, title, ex.Message & vbCrLf & vbCrLf & Lang.T("Λεπτομέρειες: ", "Details: ") & Log.FilePath)
    End Sub

    ' ---------- models ----------

    Private Sub OpenFirst()
        Dim all = Project.Everything()
        Dim last = all.FirstOrDefault(Function(d) Path.GetFileName(d) = _set.LastProject)
        Try
            If If(last, all.FirstOrDefault()) IsNot Nothing Then
                Dim p = Project.Open(If(last, all.First()))
                If _set.OldDefaults AndAlso Not File.Exists(p.ModelFile) Then p.Recipe.Engine = "classic"
                _set.OldDefaults = False
                Use(p)
                Return
            End If
        Catch ex As Exception
            Log.Write("The last model could not be opened", ex)
        End Try
        Use(Project.Create(Lang.T("Μοντέλο 1", "Model 1"), _set.Recipe))
    End Sub

    Friend Sub Use(p As Project)
        _p = p
        _set.LastProject = p.Name
        _mesh = Nothing : _undo.Clear()
        _name.Text = p.Name : _name.Fit() : _name.Width = Math.Min(_name.Width, Dip(360))
        _subject.Value = p.Recipe.Subject : _engine.Value = p.Recipe.Engine : _goal.Value = p.Recipe.Goal : _quality.Value = p.Recipe.Quality
        _bg.IsOn = p.Recipe.RemoveBackground : _turn.IsOn = p.Recipe.Turntable
        _look.Value = "photo"
        ReadRecipe()
        ShowPhotos()
        _status.Text = If(p.MadeOn.HasValue, Lang.T("Φτιάχτηκε με ", "Made with ") & EngineName(p.MadeWith) & ", " & p.MadeOn.Value.ToString("g"), "")
        _bar.Value = 0
        RefreshEdit()
        PerformLayout()
    End Sub

    Private Shared Function EngineName(id As String) As String
        Return If(id = "classic", "COLMAP + OpenMVS", "Spirula Studio")
    End Function

    Private Sub ProjectMenu()
        Dim m As New ContextMenuStrip
        Dim add = Sub(text As String, act As Action)
                      Dim i As New ToolStripMenuItem(text.Replace("&", "&&"))
                      AddHandler i.Click, Sub() act()
                      m.Items.Add(i)
                  End Sub
        add(Lang.T("Νέο μοντέλο...", "New model..."), Async Sub()
                                                            Dim n = NameDialog.Ask(Me, Lang.T("Νέο μοντέλο", "New model"), Lang.T("Όνομα", "Name"), "")
                                                            If n Is Nothing Then Return
                                                            Use(Project.Create(n, _p.Recipe))
                                                            ShowTab(False)
                                                            Await LoadModelAsync()
                                                        End Sub)
        add(Lang.T("Άνοιγμα φακέλου", "Open its folder"), Sub() Process.Start(New ProcessStartInfo(_p.Dir) With {.UseShellExecute = True})?.Dispose())
        add(Lang.T("Διαγραφή...", "Delete..."), Async Sub()
                                                     If Not MsgDialog.Ask(Me, Lang.T($"Διαγραφή του «{_p.Name}»;", $"Delete ""{_p.Name}""?"), Lang.T("Σβήνονται το μοντέλο και τα αντίγραφα των φωτογραφιών. Οι δικές σου φωτογραφίες δεν πειράζονται.", "The model and the copies of the photos are deleted. Your own photos are not touched."), Lang.T("Διαγραφή", "Delete"), True) Then Return
                                                     Try
                                                         View.Send(New JsonObject From {{"cmd", "clear"}})
                                                         Directory.Delete(_p.Dir, True)
                                                     Catch ex As Exception
                                                         Oops(Lang.T("Δεν διαγράφηκε", "It was not deleted"), ex)
                                                         Return
                                                     End Try
                                                     OpenFirst()
                                                     ShowTab(File.Exists(_p.ModelFile))
                                                     Await LoadModelAsync()
                                                 End Sub)
        Dim others = Project.Everything().Where(Function(d) d <> _p.Dir).Take(15).ToList()
        If others.Count > 0 Then m.Items.Add(New ToolStripSeparator)
        For Each d In others
            Dim dd = d
            add(Path.GetFileName(d), Async Sub()
                                         Try
                                             Use(Project.Open(dd))
                                         Catch ex As Exception
                                             Oops(Lang.T("Δεν ανοίγει αυτό το μοντέλο", "This model can't be opened"), ex)
                                             Return
                                         End Try
                                         ShowTab(File.Exists(_p.ModelFile))
                                         Await LoadModelAsync()
                                     End Sub)
        Next
        Theme.StyleMenu(m)
        AddHandler m.Closed, Sub() BeginInvoke(Sub() m.Dispose())
        m.Show(_name, 0, _name.Height + 2)
    End Sub

    Private Sub SettingsMenu(at As Control)
        Dim m As New ContextMenuStrip
        Dim add = Sub(text As String, act As Action)
                      Dim i As New ToolStripMenuItem(text)
                      AddHandler i.Click, Sub() act()
                      m.Items.Add(i)
                  End Sub
        Dim restart = Sub()
                          _set.Save() : Rebuild = True : Close()
                      End Sub
        If Not _busy Then
            add(If(Lang.Greek, "English", "Ελληνικά"), Sub()
                                                            _set.Language = If(Lang.Greek, "en", "el") : restart()
                                                        End Sub)
            add(If(Theme.Dark, Lang.T("Φωτεινή εμφάνιση", "Light theme"), Lang.T("Σκούρα εμφάνιση", "Dark theme")), Sub()
                                                                                                                            _set.Dark = Not Theme.Dark : restart()
                                                                                                                        End Sub)
        End If
        add(Lang.T("Φάκελος του ShapeWalk", "ShapeWalk's folder"), Sub() Process.Start(New ProcessStartInfo(Paths.BaseDir) With {.UseShellExecute = True})?.Dispose())
        add(Lang.T("Άδειες των εργαλείων", "Licences of the tools"), Sub()
                                                                            Dim f = Path.Combine(Paths.Tools, "licences.txt")
                                                                            Using s = GetType(MainForm).Assembly.GetManifestResourceStream("licences.txt"), o = File.Create(f) : s.CopyTo(o) : End Using
                                                                            Process.Start(New ProcessStartInfo(f) With {.UseShellExecute = True})?.Dispose()
                                                                        End Sub)
        Dim v As New ToolStripMenuItem("ShapeWalk " & GetType(MainForm).Assembly.GetName().Version.ToString(3)) With {.Enabled = False}
        m.Items.Add(v)
        Theme.StyleMenu(m)
        AddHandler m.Closed, Sub() BeginInvoke(Sub() m.Dispose())
        m.Show(at, at.Width - m.PreferredSize.Width, at.Height + 2)
    End Sub

    Private Sub ReadRecipe()
        If _p Is Nothing Then Return
        Dim r = _p.Recipe
        r.Subject = _subject.Value : r.Engine = _engine.Value : r.Goal = _goal.Value : r.Quality = _quality.Value
        r.RemoveBackground = _bg.IsOn : r.Turntable = _turn.IsOn
        _set.Recipe = r.Copy()
        _p.Save()
        _goalRow.Enabled = r.Engine = "spirula" : _goal.Enabled = _goalRow.Enabled
        Dim miss = Asset.Missing(Builder.Needs(r, Builder.HasNvidia())).Sum(Function(a) If(a.Size > 0, a.Size, 40L << 20))
        _engineNote.Text = If(r.Engine = "spirula", Lang.T("Ένα πρόγραμμα για όλα. Κάρτα NVIDIA, AMD ή Intel.", "One program for everything. NVIDIA, AMD or Intel card."), Lang.T("Η κλασική μέθοδος. Γρήγορη με NVIDIA, αργή με άλλες κάρτες.", "The classic way. Fast with NVIDIA, slow with other cards.")) &
            If(miss > 0, vbLf & Lang.T($"Λήψη {Fmt.Bytes(miss)} στην πρώτη χρήση.", $"Downloads {Fmt.Bytes(miss)} at the first use."), "")
    End Sub

    ' ---------- photos ----------

    Private Sub ShowPhotos()
        Dim f = _p.PhotoFiles()
        _blurry.Visible = False
        _count.Text = If(f.Length = 0, Lang.T("Καμία φωτογραφία ακόμα. Χρειάζονται 40 έως 100.", "No photos yet. 40 to 100 are needed."),
            Lang.T($"{f.Length} φωτογραφίες", $"{f.Length} photos") & If(f.Length < 20, vbLf & Lang.T("Λίγες: μάλλον θα λείπουν μέρη.", "Few: parts will probably be missing."), If(f.Length > 300, vbLf & Lang.T("Πολλές: θα αργήσει.", "Many: it will take long."), "")))
        Grid.Display(f)
    End Sub

    Private Sub PickPhotos()
        If _busy Then Return
        Using d As New OpenFileDialog With {.Multiselect = True, .Title = Lang.T("Φωτογραφίες του αντικειμένου", "Photos of the object"), .Filter = Lang.T("Φωτογραφίες και βίντεο", "Photos and videos") & "|*.jpg;*.jpeg;*.png;*.tif;*.tiff;*.heic;*.heif;*.webp;*.bmp;*.avif;*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.3gp"}
            If d.ShowDialog(Me) = DialogResult.OK Then Dim t = AddFilesAsync(d.FileNames)
        End Using
    End Sub

    Private Sub PickVideo()
        Using d As New OpenFileDialog With {.Title = Lang.T("Βίντεο γύρω από το αντικείμενο", "Video around the object"), .Filter = Lang.T("Βίντεο", "Videos") & "|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.3gp;*.mts;*.m2ts"}
            If d.ShowDialog(Me) = DialogResult.OK Then Dim t = AddFilesAsync(d.FileNames)
        End Using
    End Sub

    Friend Async Function AddFilesAsync(files As String()) As Task
        If _busy Then Return
        files = files.SelectMany(Function(f) If(Directory.Exists(f), Directory.GetFiles(f), {f})).OrderBy(Function(f) f, StringComparer.OrdinalIgnoreCase).ToArray()
        Dim videos = files.Where(AddressOf Pictures.IsVideo).ToArray()
        If videos.Length = 0 AndAlso Not files.Any(AddressOf Pictures.IsPhoto) Then
            MsgDialog.Info(Me, Lang.T("Δεν υπάρχουν φωτογραφίες εδώ", "There are no photos here"), Lang.T("Διάλεξε φωτογραφίες (JPG, PNG, HEIC, TIFF, WebP) ή ένα βίντεο.", "Choose photos (JPG, PNG, HEIC, TIFF, WebP) or a video."))
            Return
        End If
        _job = New CancellationTokenSource
        SetBusy(True)
        ShowTab(False)
        Try
            Say(Lang.T("Αντιγραφή φωτογραφιών", "Copying photos"), 0)
            Await Task.Run(Sub() Pictures.AddPhotos(_p, files))
            If videos.Length > 0 Then
                Await DownloadAsync({"ffmpeg"})
                For Each v In videos
                    Dim n = Await Pictures.FromVideoAsync(_p, v, _p.Recipe.VideoFrames, Sub(x) Say(Lang.T("Εικόνες από το βίντεο", "Pictures from the video"), x), _job.Token)
                    Log.Write($"{n} pictures from {Path.GetFileName(v)}")
                Next
            End If
            Say("", 0)
        Catch ex As OperationCanceledException
            Say(Lang.T("Σταμάτησε", "Stopped"), 0)
        Catch ex As Exception
            Say("", 0)
            Oops(Lang.T("Δεν προστέθηκαν όλα", "Not everything was added"), ex)
        Finally
            _job.Dispose() : _job = Nothing
            SetBusy(False)
            ShowPhotos()
        End Try
    End Function

    ' ---------- from the phone ----------

    Private Async Sub FromPhone(t As Phone.Transfer)
        If t.Outgoing Then Return
        Select Case t.State
            Case Phone.TransferState.Running
                If Not _busy Then Say(Lang.T("Λήψη από ", "Receiving from ") & t.Peer.Name, If(t.Total > 0, Math.Min(0.99, t.Done / t.Total), 0))
            Case Phone.TransferState.Reconnecting
                If Not _busy Then Say(Lang.T("Χάθηκε η σύνδεση με το κινητό, περιμένω...", "The connection with the phone was lost, waiting..."), 0)
            Case Phone.TransferState.Failed, Phone.TransferState.Cancelled
                If Not _busy Then Say(Lang.T("Η αποστολή από το κινητό σταμάτησε", "The phone stopped sending"), 0)
            Case Phone.TransferState.Done
                Await TakeWaitingAsync()
        End Select
    End Sub

    Private _taking As Boolean
    Private ReadOnly _taken As New HashSet(Of String)
    ''' <summary>Opens what has arrived from the phone, each scan as a new model. While something runs, it waits.</summary>
    Friend Async Function TakeWaitingAsync() As Task
        If _busy OrElse _taking OrElse IsDisposed OrElse (_link IsNot Nothing AndAlso _link.Receiving) Then Return
        _taking = True
        Try
            Do
                Dim d = Phone.Inbox.Waiting().FirstOrDefault(Function(x) _taken.Add(x))
                If d Is Nothing Then Exit Do
                Dim videos As String() = Nothing, p = Phone.Inbox.Take(d, _set.Recipe, videos)
                Use(p)
                ShowTab(False)
                Await LoadModelAsync()
                If videos.Length > 0 Then Await AddFilesAsync(videos)
                Phone.Inbox.Finish(d)
                If Not Directory.Exists(d) Then _taken.Remove(d)          ' the next one may have the same name
                Say(Lang.T("Ήρθε από το κινητό. Πάτα «Δημιουργία μοντέλου».", "It came from the phone. Press ""Build the model""."), 0)
            Loop
        Catch ex As Exception
            Oops(Lang.T("Οι φωτογραφίες από το κινητό δεν άνοιξαν", "The photos from the phone could not be opened"), ex)
        Finally
            _taking = False
        End Try
    End Function

    ' ---------- building ----------

    Private _shown As Long
    Private Sub Say(text As String, x As Double)
        If InvokeRequired Then
            ' the engines write thousands of lines
            Dim now = Environment.TickCount64
            If now - Interlocked.Read(_shown) < 120 AndAlso x < 1 AndAlso x > 0 Then Return
            Interlocked.Exchange(_shown, now)
            If IsHandleCreated AndAlso Not IsDisposed Then BeginInvoke(Sub() Say(text, x))
            Return
        End If
        _status.Text = text & If(text <> "" AndAlso x > 0 AndAlso x < 1, $"  {CInt(Math.Floor(x * 100))}%", "")
        _bar.Value = x
    End Sub

    Private Async Function DownloadAsync(ids As String()) As Task
        Dim miss = Asset.Missing(ids)
        If miss.Count = 0 Then Return
        Dim all = miss.Sum(Function(a) Math.Max(a.Size, 1L << 20)), before = 0L
        For Each a In miss
            Dim start = before, aa = a
            Await Downloader.EnsureAsync({a.Id}, Sub(d) Say(Lang.T("Λήψη ", "Downloading ") & d.Title & If(d.Total > 1, vbLf & $"{Fmt.Bytes(d.Done)} / {Fmt.Bytes(d.Total)}  ", ""), Math.Min(0.99, (start + Math.Min(d.Done, aa.Size)) / all)), _job.Token)
            before += Math.Max(a.Size, 1L << 20)
        Next
    End Function

    Friend Async Function BuildAsync() As Task(Of Boolean)
        If _busy Then Return False
        If File.Exists(_p.ModelFile) AndAlso _undo.Count > 0 AndAlso Not MsgDialog.Ask(Me, Lang.T("Το μοντέλο θα φτιαχτεί από την αρχή", "The model will be built again"), Lang.T("Οι διορθώσεις που έκανες θα χαθούν.", "The changes you made will be lost."), Lang.T("Συνέχεια", "Go on")) Then Return False
        _job = New CancellationTokenSource
        SetBusy(True)
        Dim clock = Stopwatch.StartNew(), ok = False, b As New Builder(_p, AddressOf Say, _job.Token)
        Try
            Await DownloadAsync(Builder.Needs(_p.Recipe, Builder.HasNvidia()))
            Await b.BuildAsync()
            ok = True
            _undo.Clear()
            Await LoadModelAsync()
            ShowTab(True)
            _bar.Value = 0
            _status.Text = Lang.T("Έτοιμο σε ", "Done in ") & Fmt.Time(clock.Elapsed.TotalSeconds) & Lang.T(" με ", " with ") & EngineName(_p.MadeWith)
        Catch ex As OperationCanceledException
            Say(Lang.T("Σταμάτησε", "Stopped"), 0)
        Catch ex As Exception
            Say(Lang.T("Δεν ολοκληρώθηκε", "It did not finish"), 0)
            Oops(Lang.T("Το μοντέλο δεν φτιάχτηκε", "The model was not built"), ex)
        Finally
            _job.Dispose() : _job = Nothing
            SetBusy(False)
            ReadRecipe()
        End Try
        If ok AndAlso b.Notes.Count > 0 AndAlso Program.SelfTest Is Nothing Then MsgDialog.Info(Me, Lang.T("Το μοντέλο είναι έτοιμο", "The model is ready"), String.Join(vbCrLf, b.Notes))
        Return ok
    End Function

    ' ---------- the finished model ----------

    Friend Async Function LoadModelAsync() As Task
        If Not File.Exists(_p.ModelFile) Then
            _mesh = Nothing
            View.Send(New JsonObject From {{"cmd", "clear"}})
            View.Mode("view", Lang.T("Δεν υπάρχει μοντέλο ακόμα", "There is no model yet"))
            _solid.Text = ""
            RefreshEdit()
            Return
        End If
        Dim p = _p
        Try
            Dim m = Await Task.Run(Function()
                                       Dim x = MeshFiles.LoadObj(p.ModelFile).Weld()
                                       MeshFiles.PaintPoints(x)
                                       Return x
                                   End Function)
            If p IsNot _p Then Return
            _mesh = m
            Await ShowMeshAsync(False)
            View.LoadSplat(If(File.Exists(p.SplatFile), p.SplatFile, Nothing))
        Catch ex As Exception
            Oops(Lang.T("Το μοντέλο δεν ανοίγει", "The model can't be opened"), ex)
        End Try
        RefreshEdit()
    End Function

    Private Async Function ShowMeshAsync(keep As Boolean) As Task
        Dim m = _mesh, f = Path.Combine(_p.Dir, "model", "view.glb")
        Dim closed = Await Task.Run(Function()
                                        MeshFiles.SaveGlb(m, f)
                                        Return MeshTools.IsClosed(m)
                                    End Function)
        If _look.Value = "splat" Then _look.Value = "photo" : View.Send(New JsonObject From {{"cmd", "look"}, {"look", "photo"}})
        View.Load3D(f, keep)
        ShowSize()
        _solid.Text = Lang.T($"{m.FaceCount:N0} τρίγωνα", $"{m.FaceCount:N0} triangles") & vbLf & If(closed, Lang.T("Κλειστό, έτοιμο για εκτύπωση", "Closed, ready to print"), Lang.T("Έχει τρύπες: κλείνουν στην εκτύπωση", "Has holes: closed for printing"))
    End Function

    Private Sub ShowSize()
        Dim lo, hi As V3
        _mesh.Bounds(lo, hi)
        Dim s = (hi - lo) * _p.MmPerUnit, cm = Math.Max(s.X, Math.Max(s.Y, s.Z)) >= 1000, k = If(cm, 0.1, 1.0)
        View.Send(New JsonObject From {{"cmd", "size"}, {"text", If(_p.MmPerUnit <= 0, Lang.T("Άγνωστο μέγεθος", "Unknown size"), $"{s.X * k:0.#} × {s.Z * k:0.#} × {s.Y * k:0.#} " & If(cm, "cm", "mm"))}})
    End Sub

    Friend Async Function EditAsync(change As Func(Of Mesh, Mesh)) As Task
        If _busy OrElse _mesh Is Nothing Then Return
        Dim old = _mesh, p = _p
        SetBusy(True)
        Say(Lang.T("Επεξεργασία", "Working"), 0)
        Try
            Dim m = Await Task.Run(Function() change(old.Clone()))
            If m.FaceCount = 0 Then Throw New InvalidOperationException(Lang.T("Δεν θα έμενε τίποτα από το μοντέλο.", "Nothing would be left of the model."))
            _undo.Push((old, p.MmPerUnit))
            If _undo.Count > 10 Then
                Dim l = _undo.Take(10).Reverse().ToList()
                _undo.Clear()
                For Each x In l : _undo.Push(x) : Next
            End If
            _mesh = m
            Await Task.Run(Sub() MeshFiles.SaveObj(m, p.ModelFile))
            Await ShowMeshAsync(True)
        Catch ex As Exception
            View.Mode("view")
            Oops(Lang.T("Δεν έγινε η αλλαγή", "The change was not made"), ex)
        Finally
            Say("", 0)
            CutMode(False)
            SetBusy(False)
        End Try
    End Function

    Private Async Sub Undo()
        If _busy OrElse _undo.Count = 0 Then Return
        Dim o = _undo.Pop()
        _mesh = o.M : _p.MmPerUnit = o.Mm : _p.Save()
        SetBusy(True)
        Try
            Await Task.Run(Sub() MeshFiles.SaveObj(o.M, _p.ModelFile))
            Await ShowMeshAsync(True)
        Catch ex As Exception
            Oops(Lang.T("Δεν έγινε η αναίρεση", "Undo did not work"), ex)
        Finally
            SetBusy(False)
        End Try
    End Sub

    Private Async Function StartAgainAsync() As Task
        If Not File.Exists(_p.OriginalFile) Then Return
        Dim f = _p.OriginalFile
        Await EditAsync(Function(m)
                            Dim x = MeshFiles.LoadObj(f).Weld()
                            MeshFiles.PaintPoints(x)
                            Return x
                        End Function)
    End Function

    ''' <summary>What the user did in the 3D view.</summary>
    Private Async Sub FromView(m As JsonElement)
        Dim point = Function(e As JsonElement) New V3(e(0).GetDouble(), e(1).GetDouble(), e(2).GetDouble())
        Select Case m.GetProperty("type").GetString()
            Case "picked"
                Dim q = m.GetProperty("points").EnumerateArray().Select(point).ToArray()
                If m.GetProperty("mode").GetString() = "floor" Then
                    Await EditAsync(Function(x)
                                        MeshTools.SetFloor(x, q(0), q(1), q(2))
                                        Return x
                                    End Function)
                Else
                    Dim t = NameDialog.Ask(Me, Lang.T("Πόσο απέχουν στην πραγματικότητα;", "How far apart are they really?"), Lang.T("Χιλιοστά (mm)", "Millimetres (mm)"), "")
                    View.Mode("view")
                    If t Is Nothing Then Return
                    Dim v As Double, d = (q(1) - q(0)).Length()
                    If Not Double.TryParse(t.Trim().Replace(","c, "."c), Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture, v) OrElse v <= 0 OrElse d < 1.0E-9 Then
                        MsgDialog.Info(Me, Lang.T("Δεν άλλαξε το μέγεθος", "The size did not change"), Lang.T("Γράψε την απόσταση σε χιλιοστά, για παράδειγμα 85 ή 12,5.", "Type the distance in millimetres, for example 85 or 12.5."))
                        Return
                    End If
                    _undo.Push((_mesh, _p.MmPerUnit))
                    _p.MmPerUnit = v / d
                    _p.Save()
                    ShowSize()
                    RefreshEdit()
                End If
            Case "box"
                Dim lo = point(m.GetProperty("min")), hi = point(m.GetProperty("max"))
                Await EditAsync(Function(x) MeshTools.Box(x, lo, hi))
            Case "look"
                _look.Value = m.GetProperty("look").GetString()
            Case "frame"
                Dim v = _video
                If v IsNot Nothing Then File.WriteAllBytes(Path.Combine(v, m.GetProperty("i").GetInt32().ToString("0000") & ".jpg"), m.GetProperty("data").GetBytesFromBase64()) : Say(Lang.T("Βίντεο", "Video"), 0.9 * m.GetProperty("i").GetInt32() / SpinFrames)
            Case "spun"
                _spun?.TrySetResult(m.GetProperty("done").GetBoolean())
            Case "loaded"
                _loaded?.TrySetResult(True)
            Case "error"
                _spun?.TrySetException(New InvalidOperationException(m.GetProperty("text").GetString()))
        End Select
    End Sub

    Friend _loaded As TaskCompletionSource(Of Boolean)
    Private _video As String, _spun As TaskCompletionSource(Of Boolean)
    Private Const SpinFrames As Integer = 240

    Private Function AskFile(filter As String, name As String) As String
        Using d As New SaveFileDialog With {.Filter = filter, .FileName = name, .OverwritePrompt = True, .AddExtension = True}
            If Directory.Exists(_set.ExportFolder) Then d.InitialDirectory = _set.ExportFolder
            If d.ShowDialog(Me) <> DialogResult.OK Then Return Nothing
            _set.ExportFolder = Path.GetDirectoryName(d.FileName)
            Return d.FileName
        End Using
    End Function

    Private Async Function SaveAsync(kind As String) As Task
        If _busy OrElse _mesh Is Nothing Then Return
        Dim mm = _p.MmPerUnit, m = _mesh, file As String
        If kind = "print" Then
            If mm <= 0 Then
                Dim t = NameDialog.Ask(Me, Lang.T("Πόσο μεγάλο να τυπωθεί;", "How large should it be printed?"), Lang.T("Η μεγαλύτερη πλευρά σε χιλιοστά (mm)", "The longest side in millimetres (mm)"), "100")
                Dim v As Double
                If t Is Nothing OrElse Not Double.TryParse(t.Trim().Replace(","c, "."c), Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture, v) OrElse v <= 0 Then Return
                Dim lo, hi As V3
                m.Bounds(lo, hi)
                mm = v / Math.Max(hi.X - lo.X, Math.Max(hi.Y - lo.Y, hi.Z - lo.Z))
            End If
            file = AskFile("3MF|*.3mf|STL|*.stl", _p.Name)
        ElseIf kind = "splat" Then
            file = AskFile("PLY|*.ply", _p.Name & " splat")
        Else
            file = AskFile("GLB|*.glb|OBJ|*.obj|PLY|*.ply", _p.Name)
        End If
        If file Is Nothing Then Return
        SetBusy(True)
        Say(Lang.T("Αποθήκευση", "Saving"), 0)
        Try
            Await Task.Run(Sub() Export(m, kind, file, mm))
            Say(Lang.T("Αποθηκεύτηκε: ", "Saved: ") & Path.GetFileName(file), 0)
        Catch ex As Exception
            Say("", 0)
            Oops(Lang.T("Δεν αποθηκεύτηκε", "It was not saved"), ex)
        Finally
            SetBusy(False)
        End Try
    End Function

    Friend Sub Export(m As Mesh, kind As String, file As String, mm As Double)
        If kind = "splat" Then IO.File.Copy(_p.SplatFile, file, True) : Return
        If kind = "print" Then
            Dim s = MeshTools.MakeSolid(m.Clone())
            If Path.GetExtension(file).ToLowerInvariant() = ".stl" Then MeshFiles.SaveStl(s, file, mm) Else MeshFiles.Save3mf(s, file, mm)
            Return
        End If
        ' games count in metres; without a known size the longest side stays 1
        Dim k = If(mm > 0, mm / 1000, 1)
        Select Case Path.GetExtension(file).ToLowerInvariant()
            Case ".obj" : MeshFiles.SaveObj(m, file, k)
            Case ".ply" : MeshFiles.SavePly(m, file, k)
            Case Else : MeshFiles.SaveGlb(m, file, k)
        End Select
    End Sub

    Private Async Function SaveVideoAsync() As Task
        If _busy OrElse _mesh Is Nothing Then Return
        Dim file = AskFile("MP4|*.mp4", _p.Name)
        If file IsNot Nothing Then Await VideoAsync(file)
    End Function

    Friend Async Function VideoAsync(file As String) As Task
        _job = New CancellationTokenSource
        SetBusy(True)
        _video = Path.Combine(_p.Dir, "video-" & Guid.NewGuid().ToString("N").Substring(0, 8))
        Directory.CreateDirectory(_video)
        Try
            Await DownloadAsync({"ffmpeg"})
            _spun = New TaskCompletionSource(Of Boolean)
            Using _job.Token.Register(Sub() BeginInvoke(Sub() View.Send(New JsonObject From {{"cmd", "stopSpin"}})))
                View.Send(New JsonObject From {{"cmd", "spin"}, {"frames", SpinFrames}, {"width", 1080}, {"height", 1080}})
                Await _spun.Task
            End Using
            _job.Token.ThrowIfCancellationRequested()
            Say(Lang.T("Βίντεο", "Video"), 0.92)
            Dim tmp = Path.Combine(_video, "out.mp4")
            Await Runner.RunAsync(Tool.Find("ffmpeg", "ffmpeg"), {"-hide_banner", "-y", "-framerate", "30", "-i", Path.Combine(_video, "%04d.jpg"), "-c:v", "libx264", "-crf", "18", "-pix_fmt", "yuv420p", "-movflags", "+faststart", tmp}, _video, Nothing, _job.Token)
            IO.File.Move(tmp, file, True)
            Say(Lang.T("Αποθηκεύτηκε: ", "Saved: ") & Path.GetFileName(file), 0)
        Catch ex As OperationCanceledException
            Say(Lang.T("Σταμάτησε", "Stopped"), 0)
        Catch ex As Exception
            Say("", 0)
            Oops(Lang.T("Το βίντεο δεν έγινε", "The video was not made"), ex)
        Finally
            Dim v = _video
            _video = Nothing
            Try
                Directory.Delete(v, True)
            Catch ex As IOException
                Log.Write("Video pictures stayed", ex)
            End Try
            _job.Dispose() : _job = Nothing
            SetBusy(False)
        End Try
    End Function

    Friend ReadOnly Property Current As Mesh
        Get
            Return _mesh
        End Get
    End Property
    Friend ReadOnly Property CurrentProject As Project
        Get
            Return _p
        End Get
    End Property
End Class

''' <summary>A thin progress line.</summary>
Public Class Bar
    Inherits Control
    Private _v As Double
    Public Property Value As Double
        Get
            Return _v
        End Get
        Set(x As Double)
            _v = x : Invalidate()
        End Set
    End Property
    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
    End Sub
    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        e.Graphics.Clear(Parent.BackColor)
        Theme.Fill(e.Graphics, New Rectangle(0, Dip(1), Width, Dip(6)), Dip(3), Theme.Hover)
        If _v > 0 Then Theme.Fill(e.Graphics, New Rectangle(0, Dip(1), Math.Max(Dip(6), CInt(Width * Math.Clamp(_v, 0, 1))), Dip(6)), Dip(3), Theme.Accent)
    End Sub
End Class

''' <summary>Asks for one line of text. Nothing = cancelled.</summary>
Public Class NameDialog
    Inherits DialogBase
    Private ReadOnly _box As New TextBox

    Private Sub New(title As String, caption As String, text As String)
        MyBase.New("ShapeWalk", 440, 196)
        AddLabel(title, 24, 20, 392, 28, False, 12, True)
        AddLabel(caption, 24, 56, 392, 22, True)
        _box.SetBounds(Dip(24), Dip(82), Dip(392), Dip(30))
        _box.Font = Theme.F(11) : _box.BackColor = Theme.Raised : _box.ForeColor = Theme.Ink : _box.BorderStyle = BorderStyle.FixedSingle
        _box.Text = text
        Body.Controls.Add(_box)
        AddButton("OK", Look.Primary, DialogResult.OK)
        AddButton(Lang.T("Άκυρο", "Cancel"), Look.Normal, DialogResult.Cancel)
        ActiveControl = _box
        _box.SelectAll()
    End Sub

    Public Shared Function Ask(owner As IWin32Window, title As String, caption As String, text As String) As String
        Using d As New NameDialog(title, caption, text)
            If d.ShowDialog(owner) <> DialogResult.OK OrElse d._box.Text.Trim() = "" Then Return Nothing
            Return d._box.Text.Trim()
        End Using
    End Function
End Class
