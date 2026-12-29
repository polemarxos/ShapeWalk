Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports ImageMagick

''' <summary>The photos of the model as small pictures. Blurry ones are marked, and a cross removes one.</summary>
Public Class PhotoGrid
    Inherits Panel

    Private Class Item
        Public File As String
        Public Pic As Bitmap
        Public Note As PhotoNote
    End Class

    Private ReadOnly _items As New List(Of Item)
    Private _stop As CancellationTokenSource
    Private _over As Integer = -1
    Private ReadOnly _logo As Bitmap = Theme.Logo(Dip(104))
    Public Property Dropping As Boolean
    Public Event RemoveClicked As Action(Of String)
    Public Event EmptyClicked As EventHandler
    ''' <summary>All small pictures are there: how many photos are blurry.</summary>
    Public Event Checked As Action(Of Integer)

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        AutoScroll = True
        BackColor = Theme.Back
    End Sub

    Public ReadOnly Property Blurry As List(Of String)
        Get
            Return _items.Where(Function(i) i.Note IsNot Nothing AndAlso i.Note.Blurry).Select(Function(i) i.File).ToList()
        End Get
    End Property

    ''' <summary>Shows these photos; pictures that are already there are kept.</summary>
    Public Async Sub Display(files As String())
        _stop?.Cancel()
        Dim cts As New CancellationTokenSource
        _stop = cts
        Dim old = _items.ToDictionary(Function(i) i.File, StringComparer.OrdinalIgnoreCase)
        _items.Clear()
        For Each f In files
            Dim i As Item = Nothing
            If old.TryGetValue(f, i) Then old.Remove(f) Else i = New Item With {.File = f}
            _items.Add(i)
        Next
        For Each i In old.Values : i.Pic?.Dispose() : Next
        Measure()
        Dim todo = _items.Where(Function(i) i.Pic Is Nothing).ToList(), size = Dip(190)
        Try
            Await Parallel.ForEachAsync(todo, New ParallelOptions With {.MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount \ 2, 1, 6), .CancellationToken = cts.Token},
                Function(i, ct)
                    Dim b As Bitmap = Nothing, n As New PhotoNote With {.File = i.File}
                    Try
                        Using m As New MagickImage(i.File)
                            m.AutoOrient()
                            Dim p = Pixels.From(m, 960)
                            n.Sharpness = Pictures.Sharpness(p)
                            m.Scale(New MagickGeometry(CUInt(size), CUInt(size)))
                            Using st As New MemoryStream(m.ToByteArray(MagickFormat.Bmp)), src = Image.FromStream(st) : b = New Bitmap(src) : End Using
                        End Using
                    Catch ex As Exception
                        Log.Write("No small picture for " & i.File, ex)
                    End Try
                    If IsHandleCreated AndAlso Not IsDisposed Then BeginInvoke(Sub()
                                                                                   i.Pic = b : i.Note = n
                                                                                   Invalidate()
                                                                               End Sub)
                    Return ValueTask.CompletedTask
                End Function)
        Catch ex As OperationCanceledException
            Return
        End Try
        If IsDisposed OrElse cts.IsCancellationRequested Then Return
        Dim finish = Sub()
                        Dim notes = _items.Where(Function(i) i.Note IsNot Nothing).Select(Function(i) i.Note).ToList()
                        Pictures.MarkBlurry(notes)
                        Invalidate()
                        RaiseEvent Checked(notes.Where(Function(n) n.Blurry).Count())
                    End Sub
        ' with no photos this runs before the window exists
        If IsHandleCreated Then BeginInvoke(finish) Else finish()
    End Sub

    Private Function Columns() As Integer
        Return Math.Max(1, (ClientSize.Width - Dip(24)) \ Dip(168))
    End Function

    Private Function Place(i As Integer) As Rectangle
        Dim c = Columns(), w = (ClientSize.Width - Dip(24)) \ c
        Return New Rectangle(Dip(16) + (i Mod c) * w + AutoScrollPosition.X, Dip(16) + (i \ c) * Dip(136) + AutoScrollPosition.Y, w - Dip(8), Dip(128))
    End Function

    Private Sub Measure()
        AutoScrollMinSize = New Size(0, If(_items.Count = 0, 0, Dip(24) + ((_items.Count + Columns() - 1) \ Columns()) * Dip(136)))
        Invalidate()
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        If _items IsNot Nothing Then Measure()
    End Sub

    Protected Overrides Sub OnScroll(se As ScrollEventArgs)
        MyBase.OnScroll(se)
        Invalidate()
    End Sub

    Private Shared Function Cross(r As Rectangle) As Rectangle
        Return New Rectangle(r.Right - Dip(30), r.Y + Dip(6), Dip(24), Dip(24))
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(Theme.Back)
        If _items.Count = 0 Then
            Dim r = Rectangle.Inflate(ClientRectangle, -Dip(24), -Dip(24))
            If r.Width < 60 OrElse r.Height < 60 Then Return
            g.SmoothingMode = SmoothingMode.AntiAlias
            If Dropping Then Theme.Fill(g, r, Dip(16), Theme.AccentSoft)
            Using p = Theme.Round(r, Dip(16)), pen As New Pen(If(Dropping, Theme.Accent, Theme.Line), Dip(2)) With {.DashStyle = DashStyle.Dash} : g.DrawPath(pen, p) : End Using
            Dim cy = r.Y + r.Height \ 2 - Dip(130)
            g.DrawImage(_logo, r.X + (r.Width - _logo.Width) \ 2, cy)
            Theme.Text(g, Lang.T("Σύρε εδώ φωτογραφίες ή βίντεο", "Drop photos or a video here"), Theme.F(18, True), New Rectangle(r.X, cy + Dip(116), r.Width, Dip(40)), Theme.Ink, CenterText)
            Dim lines = {Lang.T("Γύρισε γύρω από το αντικείμενο και τράβα μία φωτογραφία σε κάθε μικρό βήμα, 40 έως 100 συνολικά.", "Walk around the object and take a photo at every small step, 40 to 100 in total."),
                         Lang.T("Κάνε έναν γύρο χαμηλά και έναν από πιο ψηλά. Κράτα σταθερό το φως και μην αλλάζεις ζουμ.", "Go around once low and once from higher up. Keep the same light and the same zoom."),
                         Lang.T("Γυαλιστερά, διάφανα και μονόχρωμα αντικείμενα δύσκολα βγαίνουν καλά.", "Shiny, transparent and plain objects rarely come out well.")}
            For i = 0 To 2 : TextRenderer.DrawText(g, lines(i), Theme.F(10), New Rectangle(r.X + Dip(20), cy + Dip(164 + i * 26), r.Width - Dip(40), Dip(24)), Theme.Dim_, CenterText) : Next
            Return
        End If
        For i = 0 To _items.Count - 1
            Dim r = Place(i), it = _items(i)
            If r.Bottom < 0 OrElse r.Y > ClientSize.Height Then Continue For
            Theme.Fill(g, r, Dip(8), Theme.Panel)
            If it.Pic IsNot Nothing Then
                Dim k = Math.Min((r.Width - Dip(8)) / it.Pic.Width, (r.Height - Dip(8)) / it.Pic.Height), w = CInt(it.Pic.Width * k), h = CInt(it.Pic.Height * k)
                g.InterpolationMode = InterpolationMode.HighQualityBilinear
                g.DrawImage(it.Pic, r.X + (r.Width - w) \ 2, r.Y + (r.Height - h) \ 2, w, h)
            End If
            If it.Note IsNot Nothing AndAlso it.Note.Blurry Then
                Dim t = Lang.T("Κουνημένη", "Blurry"), tw = TextWidth(t, Theme.F(8.5F, True)) + Dip(16), b = New Rectangle(r.X + Dip(6), r.Bottom - Dip(28), tw, Dip(22))
                Theme.Fill(g, b, Dip(6), Theme.Danger)
                Theme.Text(g, t, Theme.F(8.5F, True), b, Color.White, CenterText)
                Theme.Border(g, r, Dip(8), Theme.Danger)
            End If
            If i = _over Then
                Theme.Fill(g, Cross(r), Dip(12), Theme.Raised)
                Icons.Draw(g, "close", Rectangle.Inflate(Cross(r), -Dip(5), -Dip(5)), Theme.Ink)
            End If
        Next
    End Sub

    Private Function Hit(p As Point) As Integer
        For i = 0 To _items.Count - 1 : If Place(i).Contains(p) Then Return i
        Next
        Return -1
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        Dim h = Hit(e.Location)
        If h <> _over Then _over = h : Invalidate()
        Cursor = If(_items.Count = 0 OrElse (h >= 0 AndAlso Cross(Place(h)).Contains(e.Location)), Cursors.Hand, Cursors.Default)
        MyBase.OnMouseMove(e)
    End Sub
    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        _over = -1 : Invalidate()
        MyBase.OnMouseLeave(e)
    End Sub
    Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
        If _items.Count = 0 Then
            RaiseEvent EmptyClicked(Me, EventArgs.Empty)
        Else
            Dim h = Hit(e.Location)
            If h >= 0 AndAlso Enabled AndAlso Cross(Place(h)).Contains(e.Location) Then RaiseEvent RemoveClicked(_items(h).File)
        End If
        MyBase.OnMouseClick(e)
    End Sub
End Class
