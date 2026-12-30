Imports System.Drawing
Imports System.IO
Imports System.Security.Cryptography
Imports System.Threading
Imports System.Windows.Forms
Imports QRCoder

''' <summary>The connection with the user's phones, seen from the windows: all events come on their thread.</summary>
Public Class PhoneLink
    Implements Phone.IQuestions, IDisposable

    Public ReadOnly Node As Phone.Node
    Private ReadOnly _form As Control
    Public Event Changed()
    Public Event Paired(p As Phone.Peer)
    Public Event QrSpent()
    Public Event Progress(t As Phone.Transfer)

    Public Sub New(form As Control, Optional port As Integer = Phone.Node.DefaultPort)
        _form = form
        Phone.Lang.Greek = Lang.Greek
        Dim s = Phone.AppSettings.Load(Path.Combine(Phone.AppPaths.DataFolder(), "settings.json"))
        s.SaveFolder = Phone.Inbox.Folder
        Phone.Incoming.Sweep(Phone.Inbox.Folder)
        Phone.Inbox.Sweep()
        Dim extra = System.Text.Encoding.ASCII.GetBytes("ShapeWalk device key")
        Dim key = Phone.Identity.LoadOrCreate(Path.Combine(Phone.AppPaths.DataFolder(), "key.dat"),
            Function(b) ProtectedData.Protect(b, extra, DataProtectionScope.CurrentUser), Function(b) ProtectedData.Unprotect(b, extra, DataProtectionScope.CurrentUser))
        Node = New Phone.Node(key, s, Me, udpPort:=port)
        AddHandler Node.PeersChanged, Sub() Post(Sub() RaiseEvent Changed())
        AddHandler Node.Paired, Sub(p) Post(Sub() RaiseEvent Paired(p))
        AddHandler Node.QrSpent, Sub() Post(Sub() RaiseEvent QrSpent())
        AddHandler Node.TransferAdded, Sub(t)
                                           If Not t.Outgoing Then
                                               SyncLock _coming
                                                   _coming.Add(t)
                                               End SyncLock
                                           End If
                                           AddHandler t.Changed, Sub(x) Post(Sub() RaiseEvent Progress(x))
                                           Post(Sub() RaiseEvent Progress(t))
                                       End Sub
        If s.PeerList().Count > 0 Then Start()          ' without a phone nothing listens on the network
    End Sub

    Private _started As Boolean
    Public Sub Start()
        If _started Then Return
        _started = True
        Node.Start()
    End Sub

    Private ReadOnly _coming As New List(Of Phone.Transfer)
    ''' <summary>Something is on its way right now: the received folders are not complete yet.</summary>
    Public ReadOnly Property Receiving As Boolean
        Get
            SyncLock _coming
                _coming.RemoveAll(Function(t) t.IsOver)
                Return _coming.Count > 0
            End SyncLock
        End Get
    End Property

    Private Sub Post(a As Action)
        Try
            If _form.IsHandleCreated AndAlso Not _form.IsDisposed Then _form.BeginInvoke(a)
        Catch ex As InvalidOperationException          ' the window has just closed
        End Try
    End Sub

    ''' <summary>Phones connect only with the QR code.</summary>
    Public Function SameCode(name As String, code As String, [stop] As CancellationToken) As Boolean Implements Phone.IQuestions.SameCode
        Return False
    End Function
    Public Function Receive(name As String, title As String, files As Integer, bytes As Long, [stop] As CancellationToken) As Boolean Implements Phone.IQuestions.Receive
        Return True
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        Node.Dispose()
    End Sub
End Class

''' <summary>QR code for the ShapeWalk app on the phone, and the phones that are already connected.</summary>
Friend Class PhoneDialog
    Inherits DialogBase

    Private ReadOnly _link As PhoneLink
    Private ReadOnly _qr As New PictureBox With {.SizeMode = PictureBoxSizeMode.Zoom, .BackColor = Color.White}
    Private ReadOnly _state As Label
    Private ReadOnly _phones As New Panel
    Private ReadOnly _firewall As New Btn(Lang.T("Να επιτρέπεται στο τείχος προστασίας", "Allow in Windows Firewall"))
    Private ReadOnly _tick As New System.Windows.Forms.Timer With {.Interval = 2000}

    Public Sub New(link As PhoneLink)
        MyBase.New(Lang.T("Κινητό", "Phone"), 620, 470)
        _link = link
        _link.Start()
        AddLabel(Lang.T("Σύνδεση με το κινητό", "Connect your phone"), 24, 18, 570, 30, False, 14, True)
        _qr.SetBounds(Dip(24), Dip(62), Dip(270), Dip(270))
        Body.Controls.Add(_qr)
        AddLabel(Lang.T("1. Άνοιξε το ShapeWalk στο κινητό.", "1. Open ShapeWalk on the phone.") & vbLf & vbLf &
                 Lang.T("2. Πάτα «Σύνδεση με υπολογιστή» και σκάναρε αυτό το QR.", "2. Tap ""Connect with a computer"" and scan this QR code.") & vbLf & vbLf &
                 Lang.T("3. Φωτογράφισε το αντικείμενο και πάτα «Αποστολή». Ανοίγει εδώ ως νέο μοντέλο.", "3. Photograph the object and tap ""Send"". It opens here as a new model."), 316, 62, 280, 150, False, 9.8F)
        _state = AddLabel(Lang.T("Το κινητό και ο υπολογιστής να είναι στο ίδιο Wi-Fi. Το ShapeWalk πρέπει να είναι ανοιχτό εδώ όταν στέλνεις.", "The phone and the computer must be on the same Wi-Fi. ShapeWalk has to be open here when you send."), 316, 214, 280, 72, True, 9)
        _firewall.SetBounds(Dip(316), Dip(290), Dip(280), Dip(32))
        AddHandler _firewall.Click, Sub()
                                        FirewallRules.AskForFirewall()
                                        ShowFirewall()
                                    End Sub
        Body.Controls.Add(_firewall)
        _phones.SetBounds(Dip(24), Dip(346), Dip(570), Dip(56))
        _phones.AutoScroll = True
        Body.Controls.Add(_phones)
        AddButton(Lang.T("Κλείσιμο", "Close"), Look.Primary, DialogResult.OK)
        AddHandler _link.Changed, AddressOf ShowPhones
        AddHandler _link.Paired, AddressOf Joined
        AddHandler _link.QrSpent, AddressOf Fresh
        AddHandler _tick.Tick, Sub()
                                   If Not _link.Node.Visible Then Fresh()          ' it turns itself off after five minutes
                               End Sub
        _tick.Start()
        Fresh()
        ShowPhones()
        ShowFirewall()
    End Sub

    Private Sub ShowFirewall()
        _firewall.Visible = FirewallRules.Firewall() <> FirewallRules.FirewallState.Allowed
    End Sub

    Private Sub Fresh()
        _link.Node.Visible = True
        Using g As New QRCodeGenerator(), d = g.CreateQrCode(_link.Node.NewQr(), QRCodeGenerator.ECCLevel.L)
            Using m As New MemoryStream(New PngByteQRCode(d).GetGraphic(8)), i = Image.FromStream(m)
                Dim old = _qr.Image
                _qr.Image = New Bitmap(i)
                old?.Dispose()
            End Using
        End Using
    End Sub

    Private Sub Joined(p As Phone.Peer)
        _state.ForeColor = Theme.Accent
        _state.Text = Lang.T("Συνδέθηκε: ", "Connected: ") & p.Name
        ShowPhones()
        Fresh()
    End Sub

    Private Sub ShowPhones()
        For Each c In _phones.Controls.Cast(Of Control).ToArray() : c.Dispose() : Next
        _phones.Controls.Clear()
        Dim y = 0
        For Each p In _link.Node.Settings.PeerList()
            Dim pp = p, on_ = _link.Node.IsOnline(p)
            Dim l As New Label With {.Text = p.Name & If(on_, Lang.T("  ·  συνδεδεμένο", "  ·  online"), ""), .AutoEllipsis = True, .UseMnemonic = False, .TextAlign = ContentAlignment.MiddleLeft, .Bounds = New Rectangle(0, y, Dip(440), Dip(30))}
            Dim b As New Btn(Lang.T("Αφαίρεση", "Remove"))
            b.SetBounds(Dip(450), y, Dip(96), Dip(30))
            AddHandler b.Click, Sub()
                                    _link.Node.Forget(pp)
                                    BeginInvoke(Sub() ShowPhones())
                                End Sub
            _phones.Controls.Add(l) : _phones.Controls.Add(b)
            y += Dip(36)
        Next
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        _tick.Dispose()
        RemoveHandler _link.Changed, AddressOf ShowPhones
        RemoveHandler _link.Paired, AddressOf Joined
        RemoveHandler _link.QrSpent, AddressOf Fresh
        _link.Node.Visible = False
        MyBase.OnFormClosed(e)
    End Sub
End Class
