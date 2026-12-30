Imports System.IO
Imports System.Drawing
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports Microsoft.Web.WebView2.Core
Imports Microsoft.Web.WebView2.WinForms

''' <summary>The 3D view. It draws with the web part of Windows (WebView2), from files inside the app: nothing comes from the internet.</summary>
Public Class ModelView
    Inherits Panel

    Private ReadOnly _web As New WebView2 With {.Dock = DockStyle.Fill}
    Private ReadOnly _ready As New TaskCompletionSource(Of Boolean)
    Private _n As Integer
    Public Event Message As Action(Of JsonElement)

    Public Sub New()
        BackColor = Theme.Back
        _web.DefaultBackgroundColor = Theme.Back
        Controls.Add(_web)
    End Sub

    ''' <summary>False when Windows has no WebView2.</summary>
    Public Async Function StartAsync() As Task(Of Boolean)
        Dim dir = Path.Combine(Paths.Tools, "viewer")
        Directory.CreateDirectory(dir)
        For Each f In {("viewer.html", "index.html"), ("viewer.js", "viewer.js")}
            Using s = GetType(ModelView).Assembly.GetManifestResourceStream(f.Item1), o = File.Create(Path.Combine(dir, f.Item2)) : s.CopyTo(o) : End Using
        Next
        Try
            Dim env = Await CoreWebView2Environment.CreateAsync(Nothing, Path.Combine(Paths.Tools, "webview"))
            Await _web.EnsureCoreWebView2Async(env)
        Catch ex As Exception
            Log.Write("The 3D view could not start", ex)
            Return False
        End Try
        With _web.CoreWebView2
            .Settings.AreDefaultContextMenusEnabled = False
            .Settings.AreDevToolsEnabled = False
            .Settings.IsStatusBarEnabled = False
            .Settings.IsZoomControlEnabled = False
            .Settings.AreBrowserAcceleratorKeysEnabled = False
            .SetVirtualHostNameToFolderMapping("view.shapewalk", dir, CoreWebView2HostResourceAccessKind.Allow)
            ' before the page opens: folders that are added later are not seen by it
            .SetVirtualHostNameToFolderMapping("model.shapewalk", Paths.Projects, CoreWebView2HostResourceAccessKind.Allow)
            AddHandler .WebMessageReceived, AddressOf Got
            .Navigate("https://view.shapewalk/index.html")
        End With
        Return Await Task.WhenAny(_ready.Task, Task.Delay(20000)) Is _ready.Task
    End Function

    Private Sub Got(sender As Object, e As CoreWebView2WebMessageReceivedEventArgs)
        Using d = JsonDocument.Parse(e.WebMessageAsJson)
            Dim t = d.RootElement.GetProperty("type").GetString()
            If t = "ready" Then
                Send(New JsonObject From {{"cmd", "theme"}, {"dark", Theme.Dark}})
                _ready.TrySetResult(True)
            ElseIf t = "loaded" Then
                Shown = True
            ElseIf t = "error" Then
                LastError = e.WebMessageAsJson
                Log.Write("3D view: " & LastError)
            End If
            RaiseEvent Message(d.RootElement.Clone())
        End Using
    End Sub

    Public Property LastError As String
    Public Property Shown As Boolean
    Public ReadOnly Property Works As Boolean
        Get
            Return _web.CoreWebView2 IsNot Nothing
        End Get
    End Property

    Public Sub Send(o As JsonObject)
        If _web.CoreWebView2 IsNot Nothing Then _web.CoreWebView2.PostWebMessageAsJson(o.ToJsonString())
    End Sub

    Public Sub Mode(name As String, Optional hint As String = "")
        Send(New JsonObject From {{"cmd", "mode"}, {"mode", name}, {"hint", hint}})
    End Sub

    Private Function Address(file As String) As String
        _n += 1                                ' a new address each time, or the old model comes from the cache
        Return $"https://model.shapewalk/{String.Join("/"c, Path.GetRelativePath(Paths.Projects, file).Split(Path.DirectorySeparatorChar).Select(AddressOf Uri.EscapeDataString))}?{_n}"
    End Function

    Public Sub Load3D(file As String, keepView As Boolean)
        If _web.CoreWebView2 IsNot Nothing Then Send(New JsonObject From {{"cmd", "load"}, {"url", Address(file)}, {"keep", keepView}})
    End Sub

    Public Sub LoadSplat(file As String)
        If _web.CoreWebView2 IsNot Nothing Then Send(New JsonObject From {{"cmd", "splat"}, {"url", If(file Is Nothing, "", Address(file))}})
    End Sub

    Public Async Function PictureAsync(file As String) As Task
        Using s = IO.File.Create(file) : Await _web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, s) : End Using
    End Function
End Class
