Imports System.Globalization
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports System.Text.Json.Nodes

''' <summary>Reads OBJ (what both engines write) and saves GLB, OBJ, STL, 3MF and PLY. Inside the app: y is up.</summary>
Public Module MeshFiles
    Private ReadOnly Inv As CultureInfo = CultureInfo.InvariantCulture

    Public Function LoadObj(file As String) As Mesh
        Dim m As New Mesh, vt As New List(Of (U As Single, V As Single)), names As New Dictionary(Of String, Integer)
        Dim dir = Path.GetDirectoryName(Path.GetFullPath(file)), current = -1, textured = False
        For Each line In IO.File.ReadLines(file)
            If line.Length < 3 Then Continue For
            If line.StartsWith("mtllib ") Then
                ReadMtl(Path.Combine(dir, line.Substring(7).Trim().Trim(""""c)), names, m)
                Continue For
            End If
            If line.StartsWith("usemtl ") Then
                Dim n = line.Substring(7).Trim()
                If Not names.TryGetValue(n, current) Then
                    current = m.Skins.Count
                    names(n) = current
                    m.Skins.Add(New Skin)
                End If
                Continue For
            End If
            Dim c0 = line(0), c1 = line(1)
            If c0 = "v"c AndAlso c1 = " "c Then
                Dim t = line.Split(" "c, StringSplitOptions.RemoveEmptyEntries)
                m.P.Add(New V3(Num(t(1)), Num(t(2)), Num(t(3))))
                If t.Length >= 7 Then
                    For k = 4 To 6 : m.Colors.Add(CByte(Math.Clamp(Num(t(k)) * 255, 0, 255))) : Next
                End If
            ElseIf c0 = "v"c AndAlso c1 = "t"c Then
                Dim t = line.Split(" "c, StringSplitOptions.RemoveEmptyEntries)
                vt.Add((CSng(Num(t(1))), CSng(Num(t(2)))))
            ElseIf c0 = "f"c AndAlso c1 = " "c Then
                Dim t = line.Split(" "c, StringSplitOptions.RemoveEmptyEntries)
                Dim vi(t.Length - 2), ti(t.Length - 2) As Integer
                For k = 1 To t.Length - 1
                    Dim q = t(k).Split("/"c)
                    vi(k - 1) = At(q(0), m.P.Count)
                    ti(k - 1) = If(q.Length > 1 AndAlso q(1) <> "", At(q(1), vt.Count), -1)
                Next
                If current < 0 AndAlso m.Skins.Count > 0 Then current = 0
                For k = 1 To vi.Length - 2
                    For Each j In {0, k, k + 1}
                        If vi(j) < 0 OrElse vi(j) >= m.P.Count Then Throw New InvalidDataException("Bad face in " & file)
                        m.F.Add(vi(j))
                        If ti(j) >= 0 AndAlso ti(j) < vt.Count Then
                            m.Uv.Add(vt(ti(j)).U) : m.Uv.Add(vt(ti(j)).V) : textured = True
                        Else
                            m.Uv.Add(0) : m.Uv.Add(0)
                        End If
                    Next
                    m.Skin.Add(Math.Max(0, current))
                Next
            End If
        Next
        If Not textured Then m.Uv.Clear()
        If m.Skins.Count = 0 Then m.Skin.Clear()
        If m.Colors.Count <> m.P.Count * 3 Then m.Colors.Clear()
        If m.FaceCount = 0 Then Throw New InvalidDataException(Lang.T("Το μοντέλο είναι άδειο.", "The model is empty."))
        Return m
    End Function

    Private Function Num(t As String) As Double
        Return Double.Parse(t, NumberStyles.Float, Inv)
    End Function

    Private Function At(t As String, count As Integer) As Integer
        Dim n = Integer.Parse(t, Inv)
        Return If(n < 0, count + n, n - 1)
    End Function

    Private Sub ReadMtl(file As String, names As Dictionary(Of String, Integer), m As Mesh)
        If Not IO.File.Exists(file) Then Return
        Dim s As Skin = Nothing
        For Each raw In IO.File.ReadLines(file)
            Dim line = raw.Trim()
            If line.StartsWith("newmtl ") Then
                s = New Skin
                names(line.Substring(7).Trim()) = m.Skins.Count
                m.Skins.Add(s)
            ElseIf s IsNot Nothing AndAlso line.StartsWith("Kd ") Then
                Dim t = line.Split(" "c, StringSplitOptions.RemoveEmptyEntries)
                s.R = CByte(Math.Clamp(Num(t(1)) * 255, 0, 255)) : s.G = CByte(Math.Clamp(Num(t(2)) * 255, 0, 255)) : s.B = CByte(Math.Clamp(Num(t(3)) * 255, 0, 255))
            ElseIf s IsNot Nothing AndAlso line.StartsWith("map_Kd ") Then
                Dim pic = Path.Combine(Path.GetDirectoryName(file), line.Substring(7).Trim().Trim(""""c))
                If IO.File.Exists(pic) Then
                    s.Data = IO.File.ReadAllBytes(pic)
                    s.IsPng = s.Data.Length > 4 AndAlso s.Data(0) = &H89
                End If
            End If
        Next
    End Sub

    ''' <summary>Rough colour of every point, read from the picture. Used for closed holes and for PLY.</summary>
    Public Sub PaintPoints(m As Mesh)
        If m.Colors.Count > 0 OrElse m.Uv.Count = 0 Then Return
        Dim pics = m.Skins.Select(Function(s) If(s.Data Is Nothing, Nothing, Pixels.Read(s.Data, 1024))).ToArray()
        Dim c(m.P.Count * 3 - 1) As Byte
        Array.Fill(c, CByte(170))
        For i = 0 To m.FaceCount - 1
            Dim s = m.Skin(i), pic = pics(s)
            For k = 0 To 2
                Dim v = m.F(i * 3 + k) * 3
                If pic Is Nothing Then
                    If m.Skins(s).Data Is Nothing AndAlso c(v) = 170 Then c(v) = m.Skins(s).R : c(v + 1) = m.Skins(s).G : c(v + 2) = m.Skins(s).B
                Else
                    Dim x = Math.Clamp(CInt(m.Uv(i * 6 + k * 2) * (pic.W - 1)), 0, pic.W - 1), y = Math.Clamp(CInt((1 - m.Uv(i * 6 + k * 2 + 1)) * (pic.H - 1)), 0, pic.H - 1)
                    Buffer.BlockCopy(pic.D, (y * pic.W + x) * 3, c, v, 3)
                End If
            Next
        Next
        m.Colors = New List(Of Byte)(c)
    End Sub

    ''' <summary>Smooth directions of the surface, one per point.</summary>
    Private Function Normals(m As Mesh) As V3()
        Dim n(m.P.Count - 1) As V3
        For i = 0 To m.FaceCount - 1
            Dim q = m.Normal(i)
            For k = 0 To 2 : n(m.F(i * 3 + k)) += q : Next
        Next
        For i = 0 To n.Length - 1
            n(i) = n(i).Unit()
            If n(i).Length() < 0.5 Then n(i) = New V3(0, 1, 0)
        Next
        Return n
    End Function

    ''' <summary>One file with the model and its pictures. GLB is always in metres.</summary>
    Public Sub SaveGlb(m As Mesh, file As String, Optional scale As Double = 1)
        Dim bin As New MemoryStream, w As New BinaryWriter(bin)
        Dim views As New JsonArray, acc As New JsonArray, prims As New JsonArray, mats As New JsonArray, texs As New JsonArray, imgs As New JsonArray
        Dim view = Function(start As Long, target As Integer) As Integer
                       Dim o As New JsonObject From {{"buffer", 0}, {"byteOffset", start}, {"byteLength", bin.Position - start}}
                       If target > 0 Then o("target") = target
                       views.Add(CType(o, JsonNode))
                       Do While bin.Position Mod 4 <> 0 : w.Write(CByte(0)) : Loop
                       Return views.Count - 1
                   End Function
        Dim nrm = Normals(m), groups = If(m.Skins.Count = 0, 1, m.Skins.Count)
        For g = 0 To groups - 1
            Dim gg = g
            Dim faces = Enumerable.Range(0, m.FaceCount).Where(Function(i) m.Skin.Count = 0 OrElse m.Skin(i) = gg).ToArray()
            If faces.Length = 0 Then Continue For
            Dim skin = If(m.Skins.Count = 0, Nothing, m.Skins(g))
            Dim pic = skin IsNot Nothing AndAlso skin.Data IsNot Nothing AndAlso m.Uv.Count > 0
            Dim colored = Not pic AndAlso m.Colors.Count > 0 AndAlso (skin Is Nothing OrElse g = 0)
            ' a point needs a copy for every different place it has in the picture
            Dim map As New Dictionary(Of (Integer, Single, Single), Integer), pts As New List(Of (V As Integer, S As Single, T As Single)), idx As New List(Of Integer)
            For Each i In faces
                For k = 0 To 2
                    Dim key = (m.F(i * 3 + k), If(pic, m.Uv(i * 6 + k * 2), 0.0F), If(pic, m.Uv(i * 6 + k * 2 + 1), 0.0F)), n As Integer
                    If Not map.TryGetValue(key, n) Then n = pts.Count : map(key) = n : pts.Add(key)
                    idx.Add(n)
                Next
            Next
            Dim lo As New V3(1.0E+30, 1.0E+30, 1.0E+30), hi As New V3(-1.0E+30, -1.0E+30, -1.0E+30)
            Dim p0 = bin.Position
            For Each q In pts
                Dim v = m.P(q.V) * scale
                Dim x = CSng(v.X), y = CSng(v.Y), z = CSng(v.Z)
                w.Write(x) : w.Write(y) : w.Write(z)
                lo = New V3(Math.Min(lo.X, x), Math.Min(lo.Y, y), Math.Min(lo.Z, z)) : hi = New V3(Math.Max(hi.X, x), Math.Max(hi.Y, y), Math.Max(hi.Z, z))
            Next
            Dim attr As New JsonObject
            acc.Add(CType(New JsonObject From {{"bufferView", view(p0, 34962)}, {"componentType", 5126}, {"count", pts.Count}, {"type", "VEC3"},
                    {"min", New JsonArray(CSng(lo.X), CSng(lo.Y), CSng(lo.Z))}, {"max", New JsonArray(CSng(hi.X), CSng(hi.Y), CSng(hi.Z))}}, JsonNode))
            attr("POSITION") = acc.Count - 1
            p0 = bin.Position
            For Each q In pts : w.Write(CSng(nrm(q.V).X)) : w.Write(CSng(nrm(q.V).Y)) : w.Write(CSng(nrm(q.V).Z)) : Next
            acc.Add(CType(New JsonObject From {{"bufferView", view(p0, 34962)}, {"componentType", 5126}, {"count", pts.Count}, {"type", "VEC3"}}, JsonNode))
            attr("NORMAL") = acc.Count - 1
            If pic Then
                p0 = bin.Position
                For Each q In pts : w.Write(q.S) : w.Write(1.0F - q.T) : Next
                acc.Add(CType(New JsonObject From {{"bufferView", view(p0, 34962)}, {"componentType", 5126}, {"count", pts.Count}, {"type", "VEC2"}}, JsonNode))
                attr("TEXCOORD_0") = acc.Count - 1
            ElseIf colored Then
                p0 = bin.Position
                For Each q In pts
                    For k = 0 To 2 : w.Write(CSng(Linear(m.Colors(q.V * 3 + k)))) : Next
                Next
                acc.Add(CType(New JsonObject From {{"bufferView", view(p0, 34962)}, {"componentType", 5126}, {"count", pts.Count}, {"type", "VEC3"}}, JsonNode))
                attr("COLOR_0") = acc.Count - 1
            End If
            p0 = bin.Position
            For Each n In idx : w.Write(CUInt(n)) : Next
            acc.Add(CType(New JsonObject From {{"bufferView", view(p0, 34963)}, {"componentType", 5125}, {"count", idx.Count}, {"type", "SCALAR"}}, JsonNode))
            Dim indices = acc.Count - 1
            Dim pbr As New JsonObject From {{"metallicFactor", 0}, {"roughnessFactor", 1}}
            If pic Then
                p0 = bin.Position
                w.Write(skin.Data)
                imgs.Add(CType(New JsonObject From {{"bufferView", view(p0, 0)}, {"mimeType", If(skin.IsPng, "image/png", "image/jpeg")}}, JsonNode))
                texs.Add(CType(New JsonObject From {{"source", imgs.Count - 1}}, JsonNode))
                pbr("baseColorTexture") = New JsonObject From {{"index", texs.Count - 1}}
            ElseIf Not colored AndAlso skin IsNot Nothing Then
                pbr("baseColorFactor") = New JsonArray(Linear(skin.R), Linear(skin.G), Linear(skin.B), 1.0)
            End If
            mats.Add(CType(New JsonObject From {{"pbrMetallicRoughness", pbr}, {"doubleSided", True}}, JsonNode))
            prims.Add(CType(New JsonObject From {{"attributes", attr}, {"indices", indices}, {"material", mats.Count - 1}}, JsonNode))
        Next
        w.Flush()
        Dim root As New JsonObject From {
            {"asset", New JsonObject From {{"version", "2.0"}, {"generator", "ShapeWalk"}}}, {"scene", 0},
            {"scenes", New JsonArray(New JsonObject From {{"nodes", New JsonArray(0)}})}, {"nodes", New JsonArray(New JsonObject From {{"mesh", 0}})},
            {"meshes", New JsonArray(New JsonObject From {{"primitives", prims}})}, {"materials", mats}, {"accessors", acc}, {"bufferViews", views},
            {"buffers", New JsonArray(New JsonObject From {{"byteLength", bin.Length}})}}
        If imgs.Count > 0 Then root("images") = imgs : root("textures") = texs
        Dim js = Encoding.UTF8.GetBytes(root.ToJsonString())
        Dim pad = (4 - js.Length Mod 4) Mod 4
        Using fs = IO.File.Create(file), o As New BinaryWriter(fs)
            o.Write(&H46546C67UI) : o.Write(2UI) : o.Write(CUInt(12 + 8 + js.Length + pad + 8 + bin.Length))
            o.Write(CUInt(js.Length + pad)) : o.Write(&H4E4F534AUI) : o.Write(js)
            For i = 1 To pad : o.Write(CByte(32)) : Next
            o.Write(CUInt(bin.Length)) : o.Write(&H4E4942UI)
            o.Flush()
            bin.Position = 0
            bin.CopyTo(fs)
        End Using
    End Sub

    Private Function Linear(b As Byte) As Double
        Dim c = b / 255.0
        Return If(c <= 0.04045, c / 12.92, Math.Pow((c + 0.055) / 1.055, 2.4))
    End Function

    ''' <summary>For 3D printers: millimetres, z up.</summary>
    Public Sub SaveStl(m As Mesh, file As String, mm As Double)
        Using fs = IO.File.Create(file), w As New BinaryWriter(New BufferedStream(fs, 1 << 20))
            w.Write(Encoding.ASCII.GetBytes("ShapeWalk".PadRight(80)))
            w.Write(CUInt(m.FaceCount))
            For i = 0 To m.FaceCount - 1
                Dim n = m.Normal(i).Unit()
                WriteUp(w, n, 1)
                For k = 0 To 2 : WriteUp(w, m.P(m.F(i * 3 + k)), mm) : Next
                w.Write(CUShort(0))
            Next
        End Using
    End Sub

    Private Sub WriteUp(w As BinaryWriter, v As V3, k As Double)
        w.Write(CSng(v.X * k)) : w.Write(CSng(-v.Z * k)) : w.Write(CSng(v.Y * k))
    End Sub

    ''' <summary>3MF: also for 3D printers, and it knows its unit (millimetres).</summary>
    Public Sub Save3mf(m As Mesh, file As String, mm As Double)
        If IO.File.Exists(file) Then IO.File.Delete(file)
        Using z = ZipFile.Open(file, ZipArchiveMode.Create)
            Put(z, "[Content_Types].xml", Sub(w) w.Write("<?xml version=""1.0"" encoding=""UTF-8""?><Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types""><Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/><Default Extension=""model"" ContentType=""application/vnd.ms-package.3dmanufacturing-3dmodel+xml""/></Types>"))
            Put(z, "_rels/.rels", Sub(w) w.Write("<?xml version=""1.0"" encoding=""UTF-8""?><Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships""><Relationship Target=""/3D/3dmodel.model"" Id=""rel0"" Type=""http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel""/></Relationships>"))
            Put(z, "3D/3dmodel.model",
                Sub(w)
                    w.Write("<?xml version=""1.0"" encoding=""UTF-8""?><model unit=""millimeter"" xml:lang=""en-US"" xmlns=""http://schemas.microsoft.com/3dmanufacturing/core/2015/02""><metadata name=""Application"">ShapeWalk</metadata><resources><object id=""1"" type=""model""><mesh><vertices>")
                    For Each v In m.P : w.Write(FormattableString.Invariant($"<vertex x=""{v.X * mm:0.#####}"" y=""{-v.Z * mm:0.#####}"" z=""{v.Y * mm:0.#####}""/>")) : Next
                    w.Write("</vertices><triangles>")
                    For i = 0 To m.FaceCount - 1 : w.Write($"<triangle v1=""{m.F(i * 3)}"" v2=""{m.F(i * 3 + 1)}"" v3=""{m.F(i * 3 + 2)}""/>") : Next
                    w.Write("</triangles></mesh></object></resources><build><item objectid=""1""/></build></model>")
                End Sub)
        End Using
    End Sub

    Private Sub Put(z As ZipArchive, name As String, write As Action(Of StreamWriter))
        Using w As New StreamWriter(z.CreateEntry(name, CompressionLevel.Optimal).Open(), New UTF8Encoding(False), 1 << 16) : write(w) : End Using
    End Sub

    ''' <summary>OBJ with its .mtl and pictures next to it.</summary>
    Public Sub SaveObj(m As Mesh, file As String, Optional scale As Double = 1)
        Dim stem = Path.GetFileNameWithoutExtension(file), dir = Path.GetDirectoryName(Path.GetFullPath(file)), safe = Text.RegularExpressions.Regex.Replace(stem, "\s", "_")
        Using w As New StreamWriter(file, False, New UTF8Encoding(False), 1 << 20)
            If m.Skins.Count > 0 Then w.Write($"mtllib {safe}.mtl" & vbLf)
            For Each v In m.P : w.Write(FormattableString.Invariant($"v {v.X * scale:R} {v.Y * scale:R} {v.Z * scale:R}{vbLf}")) : Next
            Dim uvs = m.Uv.Count > 0
            If uvs Then
                For i = 0 To m.Uv.Count \ 2 - 1 : w.Write(FormattableString.Invariant($"vt {m.Uv(i * 2):R} {m.Uv(i * 2 + 1):R}{vbLf}")) : Next
            End If
            For g = 0 To Math.Max(0, m.Skins.Count - 1)
                If m.Skins.Count > 0 Then w.Write($"usemtl skin{g}" & vbLf)
                For i = 0 To m.FaceCount - 1
                    If m.Skin.Count > 0 AndAlso m.Skin(i) <> g Then Continue For
                    w.Write("f")
                    For k = 0 To 2 : w.Write(If(uvs, $" {m.F(i * 3 + k) + 1}/{i * 3 + k + 1}", $" {m.F(i * 3 + k) + 1}")) : Next
                    w.Write(vbLf)
                Next
            Next
        End Using
        If m.Skins.Count = 0 Then Return
        Dim t As New StringBuilder
        For g = 0 To m.Skins.Count - 1
            Dim s = m.Skins(g)
            t.Append($"newmtl skin{g}" & vbLf)
            If s.Data Is Nothing Then
                t.Append(FormattableString.Invariant($"Kd {s.R / 255.0:0.####} {s.G / 255.0:0.####} {s.B / 255.0:0.####}{vbLf}"))
            Else
                Dim name = $"{safe}_{g}" & If(s.IsPng, ".png", ".jpg")
                IO.File.WriteAllBytes(Path.Combine(dir, name), s.Data)
                t.Append("Kd 1 1 1" & vbLf & "map_Kd " & name & vbLf)
            End If
        Next
        IO.File.WriteAllText(Path.Combine(dir, safe & ".mtl"), t.ToString())
    End Sub

    Public Sub SavePly(m As Mesh, file As String, Optional scale As Double = 1)
        Dim c = m.Colors.Count = m.P.Count * 3
        Using fs = IO.File.Create(file), w As New BinaryWriter(New BufferedStream(fs, 1 << 20))
            w.Write(Encoding.ASCII.GetBytes("ply" & vbLf & "format binary_little_endian 1.0" & vbLf & $"element vertex {m.P.Count}" & vbLf & "property float x" & vbLf & "property float y" & vbLf & "property float z" & vbLf &
                If(c, "property uchar red" & vbLf & "property uchar green" & vbLf & "property uchar blue" & vbLf, "") & $"element face {m.FaceCount}" & vbLf & "property list uchar int vertex_indices" & vbLf & "end_header" & vbLf))
            For i = 0 To m.P.Count - 1
                w.Write(CSng(m.P(i).X * scale)) : w.Write(CSng(m.P(i).Y * scale)) : w.Write(CSng(m.P(i).Z * scale))
                If c Then w.Write(m.Colors(i * 3)) : w.Write(m.Colors(i * 3 + 1)) : w.Write(m.Colors(i * 3 + 2))
            Next
            For i = 0 To m.FaceCount - 1
                w.Write(CByte(3))
                For k = 0 To 2 : w.Write(m.F(i * 3 + k)) : Next
            Next
        End Using
    End Sub
End Module
