Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms

''' <summary>On/off switch.</summary>
Public Class Switch
    Inherits Control

    Private _on As Boolean
    Public Event Toggled As EventHandler

    Public Property IsOn As Boolean
        Get
            Return _on
        End Get
        Set(value As Boolean)
            If _on = value Then Return
            _on = value
            Invalidate()
        End Set
    End Property

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer, True)
        Size = New Size(Dip(40), Dip(22))
        Cursor = Cursors.Hand
        AccessibleRole = AccessibleRole.CheckButton
    End Sub

    Protected Overrides Sub OnClick(e As EventArgs)
        IsOn = Not IsOn
        RaiseEvent Toggled(Me, EventArgs.Empty)
        MyBase.OnClick(e)
    End Sub

    Protected Overrides Sub OnEnabledChanged(e As EventArgs)
        MyBase.OnEnabledChanged(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(Parent.BackColor)
        Theme.Fill(g, New Rectangle(0, 0, Width - 1, Height - 1), Height \ 2, If(Not Enabled, Theme.Hover, If(IsOn, Theme.Accent, Theme.Mix(Theme.Dim_, Theme.Panel, 0.45))))
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim d = Height - Dip(6)
        Using b As New SolidBrush(If(Enabled, Color.White, Theme.Dim_))
            g.FillEllipse(b, If(IsOn, Width - d - Dip(3) - 1, Dip(3)), Dip(3) - 0.5F, d, d)
        End Using
    End Sub
End Class

''' <summary>One step of the restoration: title with a switch, and its settings below.</summary>
Public Class StepCard
    Inherits Panel

    Private ReadOnly _title As String, _icon As String
    Public ReadOnly Property Switch As Switch
    Private _bottom As Integer

    Public Sub New(title As String, icon As String, w As Integer, Optional withSwitch As Boolean = True)
        _title = title : _icon = icon
        DoubleBuffered = True
        BackColor = Theme.Panel
        Width = w
        _bottom = Dip(34)
        If withSwitch Then
            Switch = New Switch
            Switch.Location = New Point(w - Switch.Width - Dip(16), Dip(8))
            Switch.AccessibleName = title
            Controls.Add(Switch)
        End If
        Height = _bottom + Dip(8)
    End Sub

    Public Sub AddRow(c As Control, h As Integer)
        c.Bounds = New Rectangle(Dip(16), _bottom + Dip(3), Width - Dip(32), Dip(h))
        Controls.Add(c)
        _bottom = c.Bottom
        Height = _bottom + Dip(9)
    End Sub

    Public Sub EnableRows(on_ As Boolean)
        For Each c As Control In Controls
            If c IsNot Switch Then c.Enabled = on_
        Next
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Icons.Draw(e.Graphics, _icon, New Rectangle(Dip(16), Dip(10), Dip(18), Dip(18)), Theme.Accent)
        Theme.Text(e.Graphics, _title, Theme.F(9.5F, True), New Rectangle(Dip(42), Dip(6), Width - Dip(102), Dip(26)), Theme.Ink, LeftText)
        Using p As New Pen(Theme.Line)
            e.Graphics.DrawLine(p, Dip(16), Height - 1, Width - Dip(16), Height - 1)
        End Using
    End Sub
End Class

