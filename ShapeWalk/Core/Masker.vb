Imports System.IO
Imports System.Threading
Imports ImageMagick
Imports Microsoft.ML.OnnxRuntime
Imports Microsoft.ML.OnnxRuntime.Tensors

''' <summary>Finds what the photo is about (BiRefNet): white = keep, black = background and table.</summary>
Public Class Masker
    Implements IDisposable

    Private Const Side As Integer = 512
    Private ReadOnly _net As InferenceSession

    Public Sub New()
        Engines.UseOnnx()
        Dim file = Asset.ById("birefnet").Target()
        If OperatingSystem.IsWindows() Then
            Dim card = Gpu.Choose("auto")
            If card IsNot Nothing Then
                Try
                    Dim o As New SessionOptions With {.EnableMemoryPattern = False, .ExecutionMode = ExecutionMode.ORT_SEQUENTIAL}
                    o.AppendExecutionProvider_DML(card.Index)
                    _net = New InferenceSession(file, o)
                    Run(New DenseTensor(Of Single)({1, 3, Side, Side}))       ' some cards only fail when they start to work
                    Return
                Catch ex As Exception
                    Log.Write("The background model does not run on " & card.Name & ", using the processor", ex)
                    _net?.Dispose()
                End Try
            End If
        End If
        _net = New InferenceSession(file, New SessionOptions With {.EnableCpuMemArena = False, .EnableMemoryPattern = False})
    End Sub

    Private Function Run(input As DenseTensor(Of Single)) As Single()
        Using r = _net.Run({NamedOnnxValue.CreateFromTensor(_net.InputMetadata.Keys.First(), input)})
            Return r.First().AsEnumerable(Of Single)().ToArray()
        End Using
    End Function

    ''' <summary>Writes work\masks\0001.jpg.png for every picture. Returns the part of each picture that is kept.</summary>
    Public Function MakeAll(images As String, masks As String, progress As Action(Of Double), ct As CancellationToken) As List(Of Double)
        Directory.CreateDirectory(masks)
        Dim files = Directory.GetFiles(images, "*.jpg").OrderBy(Function(f) f, StringComparer.Ordinal).ToArray(), kept As New List(Of Double)
        For i = 0 To files.Length - 1
            ct.ThrowIfCancellationRequested()
            kept.Add(Make(files(i), Path.Combine(masks, Path.GetFileName(files(i)) & ".png")))
            progress?.Invoke((i + 1) / files.Length)
        Next
        Return kept
    End Function

    Private Function Make(image As String, target As String) As Double
        Using m As New MagickImage(image)
            Dim w = m.Width, h = m.Height
            m.Resize(New MagickGeometry(Side, Side) With {.IgnoreAspectRatio = True})
            Dim px = Pixels.From(m, 0), t As New DenseTensor(Of Single)({1, 3, Side, Side}), b = t.Buffer.Span
            Dim mean = {0.485F, 0.456F, 0.406F}, dev = {0.229F, 0.224F, 0.225F}, n = Side * Side
            For i = 0 To n - 1
                For c = 0 To 2 : b(c * n + i) = (px.D(i * 3 + c) / 255.0F - mean(c)) / dev(c) : Next
            Next
            Dim y = Run(t), logits = False
            For Each v In y : If v < -0.01F OrElse v > 1.01F Then logits = True : Exit For
            Next
            Dim g(n - 1) As Byte, keep = 0
            For i = 0 To n - 1
                If If(logits, y(i) > 0, y(i) > 0.5F) Then g(i) = 255 : keep += 1
            Next
            Using o As New MagickImage(g, New PixelReadSettings(Side, Side, StorageType.Char, "R"))
                o.Resize(New MagickGeometry(w, h) With {.IgnoreAspectRatio = True})
                ' a little room around the object, so that its edge is not cut off
                o.Blur(0, Math.Max(w, h) / 900.0)
                o.Threshold(New Percentage(25))
                o.Depth = 8
                o.Write(target, MagickFormat.Png8)
            End Using
            Return keep / n
        End Using
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        _net?.Dispose()
    End Sub
End Class
