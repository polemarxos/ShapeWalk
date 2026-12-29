''' <summary>Checks the colours that an engine put on a model.</summary>
Public Module Colours
    ''' <summary>
    ''' The part of the model that is completely black in its picture. Evening out the light between photos can fail in OpenMVS and
    ''' leaves black behind; even very dark objects are not exactly 0 in a photo.
    ''' </summary>
    Public Function BlackPart(obj As String) As Double
        Dim m = MeshFiles.LoadObj(obj)
        If m.Uv.Count = 0 Then Return 0
        Dim pics = m.Skins.Select(Function(k) If(k.Data Is Nothing, Nothing, Pixels.Read(k.Data, 0))).ToArray(), black = 0, all = 0
        For i = 0 To m.FaceCount - 1 Step Math.Max(1, m.FaceCount \ 20000)
            Dim q = pics(m.Skin(i))
            If q Is Nothing Then Continue For
            Dim u = (m.Uv(i * 6) + m.Uv(i * 6 + 2) + m.Uv(i * 6 + 4)) / 3, v = (m.Uv(i * 6 + 1) + m.Uv(i * 6 + 3) + m.Uv(i * 6 + 5)) / 3
            Dim x = Math.Clamp(CInt(u * q.W), 0, q.W - 1), y = Math.Clamp(CInt((1 - v) * q.H), 0, q.H - 1), at = (y * q.W + x) * 3
            all += 1
            If CInt(q.D(at)) + q.D(at + 1) + q.D(at + 2) <= 6 Then black += 1
        Next
        Return If(all = 0, 0, black / all)
    End Function
End Module
