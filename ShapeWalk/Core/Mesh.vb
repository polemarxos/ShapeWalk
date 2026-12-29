Imports System.Runtime.InteropServices

Public Structure V3
    Public X, Y, Z As Double
    Public Sub New(a As Double, b As Double, c As Double)
        X = a : Y = b : Z = c
    End Sub
    Public Shared Operator +(a As V3, b As V3) As V3
        Return New V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z)
    End Operator
    Public Shared Operator -(a As V3, b As V3) As V3
        Return New V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z)
    End Operator
    Public Shared Operator *(a As V3, k As Double) As V3
        Return New V3(a.X * k, a.Y * k, a.Z * k)
    End Operator
    Public Shared Function Dot(a As V3, b As V3) As Double
        Return a.X * b.X + a.Y * b.Y + a.Z * b.Z
    End Function
    Public Shared Function Cross(a As V3, b As V3) As V3
        Return New V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X)
    End Function
    Public Function Length() As Double
        Return Math.Sqrt(X * X + Y * Y + Z * Z)
    End Function
    Public Function Unit() As V3
        Dim l = Length()
        Return If(l < 1.0E-300, New V3(0, 0, 0), Me * (1 / l))
    End Function
End Structure

''' <summary>A picture that is wrapped around the model, or (Data = Nothing) one plain colour for closed holes.</summary>
Public Class Skin
    Public Property Data As Byte()
    Public Property IsPng As Boolean
    Public Property R As Byte = 200
    Public Property G As Byte = 200
    Public Property B As Byte = 200
End Class

''' <summary>A triangle model: shared points, three points per face, and for every corner a place in the picture (0,0 = lower left).</summary>
Public Class Mesh
    Public P As New List(Of V3)
    ''' <summary>3 point numbers per face.</summary>
    Public F As New List(Of Integer)
    ''' <summary>6 numbers per face: u, v of each corner. Empty when there is no picture.</summary>
    Public Uv As New List(Of Single)
    ''' <summary>Number of the skin of each face.</summary>
    Public Skin As New List(Of Integer)
    Public Skins As New List(Of Skin)
    ''' <summary>Colour of each point (r, g, b), or empty.</summary>
    Public Colors As New List(Of Byte)

    Public ReadOnly Property FaceCount As Integer
        Get
            Return F.Count \ 3
        End Get
    End Property

    Public Function Clone() As Mesh
        Return New Mesh With {.P = New List(Of V3)(P), .F = New List(Of Integer)(F), .Uv = New List(Of Single)(Uv), .Skin = New List(Of Integer)(Skin), .Skins = New List(Of Skin)(Skins), .Colors = New List(Of Byte)(Colors)}
    End Function

    Public Sub Bounds(ByRef lo As V3, ByRef hi As V3)
        lo = New V3(Double.MaxValue, Double.MaxValue, Double.MaxValue)
        hi = New V3(Double.MinValue, Double.MinValue, Double.MinValue)
        For Each q In P
            lo = New V3(Math.Min(lo.X, q.X), Math.Min(lo.Y, q.Y), Math.Min(lo.Z, q.Z))
            hi = New V3(Math.Max(hi.X, q.X), Math.Max(hi.Y, q.Y), Math.Max(hi.Z, q.Z))
        Next
        If P.Count = 0 Then lo = New V3 : hi = New V3
    End Sub

    Public Function Normal(face As Integer) As V3
        Dim a = P(F(face * 3)), b = P(F(face * 3 + 1)), c = P(F(face * 3 + 2))
        Return V3.Cross(b - a, c - a)
    End Function

    ''' <summary>The volume inside a closed model; negative when it is inside out.</summary>
    Public Function Volume() As Double
        Dim s = 0.0
        For i = 0 To FaceCount - 1
            s += V3.Dot(P(F(i * 3)), V3.Cross(P(F(i * 3 + 1)), P(F(i * 3 + 2))))
        Next
        Return s / 6
    End Function

    ''' <summary>A new model with only some of the faces, and only the points they need.</summary>
    Public Function Keep(which As Func(Of Integer, Boolean)) As Mesh
        Dim m As New Mesh With {.Skins = New List(Of Skin)(Skins)}
        Dim map(Math.Max(0, P.Count - 1)) As Integer
        Array.Fill(map, -1)
        For i = 0 To FaceCount - 1
            If Not which(i) Then Continue For
            For k = 0 To 2
                Dim v = F(i * 3 + k)
                If map(v) < 0 Then
                    map(v) = m.P.Count
                    m.P.Add(P(v))
                    If Colors.Count > 0 Then m.Colors.Add(Colors(v * 3)) : m.Colors.Add(Colors(v * 3 + 1)) : m.Colors.Add(Colors(v * 3 + 2))
                End If
                m.F.Add(map(v))
            Next
            If Uv.Count > 0 Then
                For k = 0 To 5 : m.Uv.Add(Uv(i * 6 + k)) : Next
            End If
            If Skin.Count > 0 Then m.Skin.Add(Skin(i))
        Next
        Return m
    End Function

    ''' <summary>Joins points at the same place (engines split them where the picture has a seam) and drops faces without area.</summary>
    Public Function Weld() As Mesh
        Dim seen As New Dictionary(Of (Single, Single, Single), Integer)(P.Count)
        Dim map(Math.Max(0, P.Count - 1)) As Integer
        Dim m As New Mesh With {.Skins = New List(Of Skin)(Skins)}
        For i = 0 To P.Count - 1
            Dim key = (CSng(P(i).X), CSng(P(i).Y), CSng(P(i).Z)), at As Integer
            If Not seen.TryGetValue(key, at) Then
                at = m.P.Count
                seen(key) = at
                m.P.Add(P(i))
                If Colors.Count > 0 Then m.Colors.Add(Colors(i * 3)) : m.Colors.Add(Colors(i * 3 + 1)) : m.Colors.Add(Colors(i * 3 + 2))
            End If
            map(i) = at
        Next
        For i = 0 To FaceCount - 1
            Dim a = map(F(i * 3)), b = map(F(i * 3 + 1)), c = map(F(i * 3 + 2))
            If a = b OrElse b = c OrElse a = c Then Continue For
            m.F.Add(a) : m.F.Add(b) : m.F.Add(c)
            If Uv.Count > 0 Then
                For k = 0 To 5 : m.Uv.Add(Uv(i * 6 + k)) : Next
            End If
            If Skin.Count > 0 Then m.Skin.Add(Skin(i))
        Next
        Return m
    End Function
End Class

''' <summary>Everything the user can do to a finished model.</summary>
Public Module MeshTools
    ''' <summary>A pair, not one long number: .NET would put the edges of neighbouring points all in the same place of a dictionary.</summary>
    Private Function Edge(a As Integer, b As Integer) As (A As Integer, B As Integer)
        Return (a, b)
    End Function

    ''' <summary>Edges that belong to one face only: start point -> end point, in the direction of the face.</summary>
    Private Function OpenEdges(m As Mesh) As List(Of (A As Integer, B As Integer))
        Dim n As New Dictionary(Of (A As Integer, B As Integer), Integer)(m.F.Count)
        For i = 0 To m.FaceCount - 1
            For k = 0 To 2
                Dim e = Edge(m.F(i * 3 + k), m.F(i * 3 + (k + 1) Mod 3))
                CollectionsMarshal.GetValueRefOrAddDefault(n, e, Nothing) += 1
            Next
        Next
        Dim r As New List(Of (A As Integer, B As Integer))
        For Each x In n
            Dim a = x.Key.A, b = x.Key.B, back As Integer
            n.TryGetValue(Edge(b, a), back)
            If back = 0 Then r.Add((a, b))
        Next
        Return r
    End Function

    ''' <summary>The holes: each is a closed ring of points.</summary>
    Public Function Holes(m As Mesh) As List(Of List(Of Integer))
        Dim nextOf As New Dictionary(Of Integer, List(Of Integer))
        For Each e In OpenEdges(m)
            Dim l As List(Of Integer) = Nothing
            If Not nextOf.TryGetValue(e.A, l) Then l = New List(Of Integer) : nextOf(e.A) = l
            l.Add(e.B)
        Next
        Dim rings As New List(Of List(Of Integer))
        For Each start In nextOf.Keys.ToArray()
            Do While nextOf(start).Count > 0
                ' walk along open edges; when the walk meets itself, the part in between is a ring of its own
                Dim path As New List(Of Integer) From {start}, at As New Dictionary(Of Integer, Integer) From {{start, 0}}
                Dim here = start
                Do
                    Dim l As List(Of Integer) = Nothing
                    If Not nextOf.TryGetValue(here, l) OrElse l.Count = 0 Then Exit Do
                    here = l(l.Count - 1)
                    l.RemoveAt(l.Count - 1)
                    Dim i As Integer
                    If at.TryGetValue(here, i) Then
                        Dim ring = path.GetRange(i, path.Count - i)
                        If ring.Count >= 3 Then rings.Add(ring)
                        For Each v In ring : at.Remove(v) : Next
                        path.RemoveRange(i, path.Count - i)
                    End If
                    at(here) = path.Count
                    path.Add(here)
                Loop
            Loop
        Next
        Return rings
    End Function

    Public Function IsClosed(m As Mesh) As Boolean
        Return m.FaceCount > 0 AndAlso OpenEdges(m).Count = 0
    End Function

    ''' <summary>Closes holes with up to maxEdges edges (0 = all). Returns how many were closed.</summary>
    Public Function FillHoles(m As Mesh, Optional maxEdges As Integer = 0) As Integer
        Dim n = 0
        For Each ring In Holes(m)
            If maxEdges > 0 AndAlso ring.Count > maxEdges Then Continue For
            ring.Reverse()              ' the new faces look the same way as their neighbours
            Fill(m, ring)
            n += 1
        Next
        Return n
    End Function

    Private Sub Fill(m As Mesh, ring As List(Of Integer))
        Dim skin = PatchSkin(m, ring)
        If ring.Count = 3 Then
            AddFace(m, ring(0), ring(1), ring(2), skin)
            Return
        End If
        ' flat view of the ring
        Dim c As New V3, nrm As New V3
        For Each v In ring : c += m.P(v) : Next
        c *= 1 / ring.Count
        For i = 0 To ring.Count - 1 : nrm += V3.Cross(m.P(ring(i)) - c, m.P(ring((i + 1) Mod ring.Count)) - c) : Next
        nrm = nrm.Unit()
        Dim ax = V3.Cross(If(Math.Abs(nrm.X) < 0.8, New V3(1, 0, 0), New V3(0, 1, 0)), nrm).Unit()
        Dim ay = V3.Cross(nrm, ax)
        Dim xy = ring.Select(Function(v) (X:=V3.Dot(m.P(v) - c, ax), Y:=V3.Dot(m.P(v) - c, ay))).ToArray()
        Dim size = 0.0, off = 0.0
        For i = 0 To ring.Count - 1
            size = Math.Max(size, (m.P(ring(i)) - c).Length())
            off = Math.Max(off, Math.Abs(V3.Dot(m.P(ring(i)) - c, nrm)))
        Next
        If off < size * 0.35 AndAlso ring.Count <= 30000 Then
            Dim parts = Ears(xy)
            If parts IsNot Nothing Then
                For Each q In parts : AddFace(m, ring(q.A), ring(q.B), ring(q.C), skin) : Next
                Return
            End If
        End If
        ' a very bent hole: a point in the middle, joined to every edge
        Dim mid = m.P.Count
        m.P.Add(c)
        If m.Colors.Count > 0 Then m.Colors.Add(m.Skins(skin).R) : m.Colors.Add(m.Skins(skin).G) : m.Colors.Add(m.Skins(skin).B)
        For i = 0 To ring.Count - 1 : AddFace(m, ring(i), ring((i + 1) Mod ring.Count), mid, skin) : Next
    End Sub

    ''' <summary>Cuts a flat ring into triangles, one corner at a time. Nothing when the ring crosses itself.</summary>
    Friend Function Ears(xy As (X As Double, Y As Double)()) As List(Of (A As Integer, B As Integer, C As Integer))
        Dim n = xy.Length, res As New List(Of (A As Integer, B As Integer, C As Integer))
        Dim area = 0.0
        For i = 0 To n - 1 : area += xy(i).X * xy((i + 1) Mod n).Y - xy((i + 1) Mod n).X * xy(i).Y : Next
        If area <= 0 Then Return Nothing
        Dim prev(n - 1), nxt(n - 1) As Integer
        For i = 0 To n - 1 : prev(i) = (i + n - 1) Mod n : nxt(i) = (i + 1) Mod n : Next
        Dim turn = Function(a As Integer, b As Integer, c As Integer) (xy(b).X - xy(a).X) * (xy(c).Y - xy(a).Y) - (xy(b).Y - xy(a).Y) * (xy(c).X - xy(a).X)
        ' only corners that point inwards can be in the way, and an inward corner never comes back once it is gone
        Dim inward = Enumerable.Range(0, n).Where(Function(i) turn(prev(i), i, nxt(i)) <= 0).ToList()
        Dim gone(n - 1) As Boolean, work = 0L
        Dim left = n, here = 0, tries = 0
        Do While left > 3
            Dim a = prev(here), c = nxt(here), ok = turn(a, here, c) > 0
            If ok Then
                Dim pa = xy(a), pb = xy(here), pc = xy(c)
                Dim x0 = Math.Min(pa.X, Math.Min(pb.X, pc.X)), x1 = Math.Max(pa.X, Math.Max(pb.X, pc.X)), y0 = Math.Min(pa.Y, Math.Min(pb.Y, pc.Y)), y1 = Math.Max(pa.Y, Math.Max(pb.Y, pc.Y))
                work += inward.Count
                For Each q In inward
                    Dim p = xy(q)
                    If p.X < x0 OrElse p.X > x1 OrElse p.Y < y0 OrElse p.Y > y1 OrElse gone(q) OrElse q = a OrElse q = here OrElse q = c Then Continue For
                    If turn(a, here, q) >= 0 AndAlso turn(here, c, q) >= 0 AndAlso turn(c, a, q) >= 0 Then ok = False : Exit For
                Next
                If work > 400000000L Then Return Nothing        ' an outline that crosses itself again and again
            End If
            If ok Then
                res.Add((a, here, c))
                nxt(a) = c : prev(c) = a
                gone(here) = True
                left -= 1 : tries = 0
                If left Mod 256 = 0 Then inward.RemoveAll(Function(i) gone(i) OrElse turn(prev(i), i, nxt(i)) > 0)
                here = nxt(c)
            Else
                here = nxt(here)
                tries += 1
                If tries > left Then
                    ' only points on one line are left: they need faces without area, so that the model stays closed
                    Dim flat = here, found = False
                    For i = 1 To left
                        If Math.Abs(turn(prev(flat), flat, nxt(flat))) <= area * 1.0E-12 Then found = True : Exit For
                        flat = nxt(flat)
                    Next
                    If Not found Then Return Nothing
                    res.Add((prev(flat), flat, nxt(flat)))
                    nxt(prev(flat)) = nxt(flat) : prev(nxt(flat)) = prev(flat)
                    gone(flat) = True
                    here = nxt(flat) : left -= 1 : tries = 0
                End If
            End If
        Loop
        res.Add((prev(here), here, nxt(here)))
        Return res
    End Function

    Private Sub AddFace(m As Mesh, a As Integer, b As Integer, c As Integer, skin As Integer)
        m.F.Add(a) : m.F.Add(b) : m.F.Add(c)
        If m.Uv.Count > 0 Then
            For k = 0 To 5 : m.Uv.Add(0) : Next
        End If
        If m.Skin.Count > 0 OrElse m.Skins.Count > 0 Then m.Skin.Add(skin)
    End Sub

    ''' <summary>A plain colour close to what is around the hole.</summary>
    Private Function PatchSkin(m As Mesh, ring As List(Of Integer)) As Integer
        Dim r = 170L, g = 170L, b = 170L
        If m.Colors.Count > 0 Then
            r = 0 : g = 0 : b = 0
            For Each v In ring : r += m.Colors(v * 3) : g += m.Colors(v * 3 + 1) : b += m.Colors(v * 3 + 2) : Next
            r \= ring.Count : g \= ring.Count : b \= ring.Count
        End If
        ' few different colours, not a new one for every small hole
        r = Math.Min(255, r \ 16 * 16 + 8) : g = Math.Min(255, g \ 16 * 16 + 8) : b = Math.Min(255, b \ 16 * 16 + 8)
        If m.Skins.Count = 0 Then
            m.Skins.Add(New Skin)       ' the skin of the faces that are already there
            For i = 0 To m.FaceCount - 1 : m.Skin.Add(0) : Next
        End If
        For i = 0 To m.Skins.Count - 1
            Dim s = m.Skins(i)
            If s.Data Is Nothing AndAlso s.R = r AndAlso s.G = g AndAlso s.B = b Then Return i
        Next
        m.Skins.Add(New Skin With {.R = CByte(r), .G = CByte(g), .B = CByte(b)})
        Return m.Skins.Count - 1
    End Function

    ''' <summary>Separate pieces: for every face the number of its piece, and how many faces each piece has.</summary>
    Public Function Pieces(m As Mesh, ByRef sizes As Integer()) As Integer()
        Dim up = Enumerable.Range(0, m.P.Count).ToArray()
        Dim find = Function(i As Integer) As Integer
                       Do While up(i) <> i
                           up(i) = up(up(i))
                           i = up(i)
                       Loop
                       Return i
                   End Function
        For i = 0 To m.FaceCount - 1
            Dim a = find(m.F(i * 3))
            For k = 1 To 2
                Dim b = find(m.F(i * 3 + k))
                If a <> b Then up(b) = a
            Next
        Next
        Dim ids As New Dictionary(Of Integer, Integer), count As New List(Of Integer), res(Math.Max(0, m.FaceCount - 1)) As Integer
        For i = 0 To m.FaceCount - 1
            Dim root = find(m.F(i * 3)), id As Integer
            If Not ids.TryGetValue(root, id) Then id = count.Count : ids(root) = id : count.Add(0)
            res(i) = id
            count(id) += 1
        Next
        sizes = count.ToArray()
        Return res
    End Function

    ''' <summary>Keeps pieces with at least this part of the faces of the largest one (1 = only the largest).</summary>
    Public Function DropSmall(m As Mesh, Optional share As Double = 1) As Mesh
        If m.FaceCount = 0 Then Return m
        Dim sizes As Integer() = Nothing
        Dim id = Pieces(m, sizes)
        Dim most = sizes.Max(), first = Array.IndexOf(sizes, most)
        Return m.Keep(Function(f) id(f) = first OrElse (share < 1 AndAlso sizes(id(f)) >= most * share))
    End Function

    ''' <summary>Keeps what is on the side the normal points to. Faces on the plane are cut exactly.</summary>
    Public Function Cut(m As Mesh, normal As V3, distance As Double) As Mesh
        normal = normal.Unit()
        Dim d(Math.Max(0, m.P.Count - 1)) As Double
        For i = 0 To m.P.Count - 1 : d(i) = V3.Dot(m.P(i), normal) - distance : Next
        Dim lo, hi As V3
        m.Bounds(lo, hi)
        Dim eps = (hi - lo).Length() * 1.0E-9
        For i = 0 To d.Length - 1 : If Math.Abs(d(i)) < eps Then d(i) = 0
        Next
        Dim r As New Mesh With {.Skins = New List(Of Skin)(m.Skins), .P = New List(Of V3)(m.P), .Colors = New List(Of Byte)(m.Colors)}
        Dim mids As New Dictionary(Of (A As Integer, B As Integer), Integer)
        Dim uvs = m.Uv.Count > 0, skins = m.Skin.Count > 0
        For i = 0 To m.FaceCount - 1
            Dim idx As New List(Of Integer)(4), tex As New List(Of (U As Single, V As Single))(4)
            For k = 0 To 2
                Dim k2 = (k + 1) Mod 3
                Dim a = m.F(i * 3 + k), b = m.F(i * 3 + k2)
                Dim ta = If(uvs, (m.Uv(i * 6 + k * 2), m.Uv(i * 6 + k * 2 + 1)), (0.0F, 0.0F))
                Dim tb = If(uvs, (m.Uv(i * 6 + k2 * 2), m.Uv(i * 6 + k2 * 2 + 1)), (0.0F, 0.0F))
                If d(a) >= 0 Then idx.Add(a) : tex.Add(ta)
                If (d(a) > 0 AndAlso d(b) < 0) OrElse (d(a) < 0 AndAlso d(b) > 0) Then
                    ' both faces of an edge must get the same new point
                    Dim lowEnd = Math.Min(a, b), highEnd = Math.Max(a, b), key = Edge(lowEnd, highEnd), at As Integer
                    If Not mids.TryGetValue(key, at) Then
                        Dim s = d(lowEnd) / (d(lowEnd) - d(highEnd))
                        at = r.P.Count
                        r.P.Add(m.P(lowEnd) + (m.P(highEnd) - m.P(lowEnd)) * s)
                        If m.Colors.Count > 0 Then
                            For q = 0 To 2 : r.Colors.Add(CByte(m.Colors(lowEnd * 3 + q) + (CInt(m.Colors(highEnd * 3 + q)) - m.Colors(lowEnd * 3 + q)) * s)) : Next
                        End If
                        mids(key) = at
                    End If
                    Dim t = CSng(d(a) / (d(a) - d(b)))
                    idx.Add(at)
                    tex.Add((ta.Item1 + (tb.Item1 - ta.Item1) * t, ta.Item2 + (tb.Item2 - ta.Item2) * t))
                End If
            Next
            For k = 1 To idx.Count - 2
                If idx(0) = idx(k) OrElse idx(k) = idx(k + 1) OrElse idx(0) = idx(k + 1) Then Continue For
                r.F.Add(idx(0)) : r.F.Add(idx(k)) : r.F.Add(idx(k + 1))
                If uvs Then
                    For Each q In {0, k, k + 1} : r.Uv.Add(tex(q).U) : r.Uv.Add(tex(q).V) : Next
                End If
                If skins Then r.Skin.Add(m.Skin(i))
            Next
        Next
        Return r.Keep(Function(f) True)
    End Function

    ''' <summary>Keeps what is inside the box.</summary>
    Public Function Box(m As Mesh, lo As V3, hi As V3) As Mesh
        m = Cut(m, New V3(1, 0, 0), lo.X) : m = Cut(m, New V3(-1, 0, 0), -hi.X)
        m = Cut(m, New V3(0, 1, 0), lo.Y) : m = Cut(m, New V3(0, -1, 0), -hi.Y)
        m = Cut(m, New V3(0, 0, 1), lo.Z)
        Return Cut(m, New V3(0, 0, -1), -hi.Z)
    End Function

    ''' <summary>Turns and moves the model so that the plane through three points becomes the floor (y = 0), with the model above it.</summary>
    Public Sub SetFloor(m As Mesh, a As V3, b As V3, c As V3)
        Dim n = V3.Cross(b - a, c - a).Unit()
        If n.Length() < 0.5 Then Throw New ArgumentException(Lang.T("Τα τρία σημεία είναι σε μία γραμμή. Διάλεξε σημεία πιο μακριά μεταξύ τους.", "The three points are on one line. Choose points further apart."))
        Dim above = 0.0
        For Each q In m.P : above += V3.Dot(q - a, n) : Next
        If above < 0 Then n *= -1
        Turn(m, n, New V3(0, 1, 0))
        ' the points moved with the model
        Dim floor = V3.Dot(a, n)
        Dim lo, hi As V3
        m.Bounds(lo, hi)
        Dim shift As New V3(-(lo.X + hi.X) / 2, -floor, -(lo.Z + hi.Z) / 2)
        For i = 0 To m.P.Count - 1 : m.P(i) += shift : Next
    End Sub

    ''' <summary>Rotates the model around 0 so that direction "from" becomes "toward".</summary>
    Public Sub Turn(m As Mesh, from As V3, toward As V3)
        from = from.Unit() : toward = toward.Unit()
        Dim axis = V3.Cross(from, toward), co = V3.Dot(from, toward), s = axis.Length()
        If s < 1.0E-12 Then
            If co > 0 Then Return
            axis = V3.Cross(from, If(Math.Abs(from.X) < 0.8, New V3(1, 0, 0), New V3(0, 1, 0))).Unit()
            s = 0
        Else
            axis *= 1 / s
        End If
        For i = 0 To m.P.Count - 1
            Dim v = m.P(i)
            m.P(i) = v * co + V3.Cross(axis, v) * s + axis * (V3.Dot(axis, v) * (1 - co))
        Next
    End Sub

    Public Sub Resize(m As Mesh, k As Double)
        For i = 0 To m.P.Count - 1 : m.P(i) *= k : Next
    End Sub

    ''' <summary>Smooths bumps without shrinking the model (Taubin). Open edges stay in place.</summary>
    Public Sub Smooth(m As Mesh, rounds As Integer)
        Dim near As New List(Of HashSet(Of Integer))(m.P.Count)
        For i = 0 To m.P.Count - 1 : near.Add(New HashSet(Of Integer)) : Next
        For i = 0 To m.FaceCount - 1
            For k = 0 To 2
                Dim a = m.F(i * 3 + k), b = m.F(i * 3 + (k + 1) Mod 3)
                near(a).Add(b) : near(b).Add(a)
            Next
        Next
        Dim fixed_ As New HashSet(Of Integer)
        For Each e In OpenEdges(m) : fixed_.Add(e.A) : fixed_.Add(e.B) : Next
        For r = 1 To rounds * 2
            Dim k = If(r Mod 2 = 1, 0.5, -0.53), old = m.P.ToArray()
            For i = 0 To old.Length - 1
                If near(i).Count = 0 OrElse fixed_.Contains(i) Then Continue For
                Dim s As New V3
                For Each q In near(i) : s += old(q) : Next
                m.P(i) = old(i) + (s * (1 / near(i).Count) - old(i)) * k
            Next
        Next
    End Sub

    ''' <summary>Ready for a 3D printer: one closed piece, the right side out, standing on the plate.</summary>
    Public Function MakeSolid(m As Mesh) As Mesh
        Dim r = DropSmall(m.Weld())
        ' closing one hole can leave another where two rings touched in a point
        For i = 1 To 4
            If FillHoles(r) = 0 Then Exit For
        Next
        If r.Volume() < 0 Then Flip(r)
        Return r
    End Function

    Private Sub Flip(m As Mesh)
        For i = 0 To m.FaceCount - 1
            Dim t = m.F(i * 3 + 1) : m.F(i * 3 + 1) = m.F(i * 3 + 2) : m.F(i * 3 + 2) = t
            If m.Uv.Count > 0 Then
                For k = 0 To 1
                    Dim u = m.Uv(i * 6 + 2 + k) : m.Uv(i * 6 + 2 + k) = m.Uv(i * 6 + 4 + k) : m.Uv(i * 6 + 4 + k) = u
                Next
            End If
        Next
    End Sub
End Module
