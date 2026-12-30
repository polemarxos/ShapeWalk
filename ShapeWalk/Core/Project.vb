Imports System.IO
Imports System.Text.Json

''' <summary>The user's choices for one model.</summary>
Public Class Recipe
    ''' <summary>object, large, person, room</summary>
    Public Property Subject As String = "object"
    ''' <summary>spirula or classic (COLMAP + OpenMVS)</summary>
    Public Property Engine As String = "classic"
    ''' <summary>fast, normal, high</summary>
    Public Property Quality As String = "normal"
    ''' <summary>Spirula only: "shape" for printing and games, "look" for the most realistic picture.</summary>
    Public Property Goal As String = "shape"
    Public Property RemoveBackground As Boolean = True
    ''' <summary>The object turned on a plate and the camera stood still: the background must not be used to find the cameras.</summary>
    Public Property Turntable As Boolean
    ''' <summary>How many pictures to take out of a video.</summary>
    Public Property VideoFrames As Integer = 120

    Public Sub Fix()
        If Not {"object", "large", "person", "room"}.Contains(Subject) Then Subject = "object"
        If Not {"spirula", "classic"}.Contains(Engine) Then Engine = "classic"
        If Not {"fast", "normal", "high"}.Contains(Quality) Then Quality = "normal"
        If Not {"shape", "look"}.Contains(Goal) Then Goal = "shape"
        VideoFrames = Math.Clamp(VideoFrames, 30, 400)
    End Sub

    Public Function Copy() As Recipe
        Return DirectCast(MemberwiseClone(), Recipe)
    End Function
End Class

''' <summary>A model with its photos, in a folder of its own under "projects".</summary>
Public Class Project
    Public Property Name As String = ""
    Public Property Recipe As New Recipe
    ''' <summary>Millimetres for one unit of the model; 0 = the real size is not known yet.</summary>
    Public Property MmPerUnit As Double
    ''' <summary>The engine that made the model that is there now.</summary>
    Public Property MadeWith As String = ""
    Public Property MadeOn As Date?
    Private _dir As String

    Public ReadOnly Property Dir As String
        Get
            Return _dir
        End Get
    End Property
    ''' <summary>The user's photos, copied.</summary>
    Public ReadOnly Property Photos As String
        Get
            Return Path.Combine(_dir, "photos")
        End Get
    End Property
    ''' <summary>
    ''' What the engines work with: one folder for all models, emptied before each build. It is not in the model's own folder,
    ''' because the engines do not understand Greek letters in a path.
    ''' </summary>
    Public ReadOnly Property Work As String
        Get
            Return Latin.Folder(Path.Combine(Paths.Tools, "work"))
        End Get
    End Property
    Public ReadOnly Property ModelFile As String
        Get
            Return Path.Combine(_dir, "model", "model.obj")
        End Get
    End Property
    ''' <summary>The model as the engine made it, for "Start again".</summary>
    Public ReadOnly Property OriginalFile As String
        Get
            Return Path.Combine(_dir, "model", "original", "model.obj")
        End Get
    End Property
    Public ReadOnly Property SplatFile As String
        Get
            Return Path.Combine(_dir, "model", "splat.ply")
        End Get
    End Property

    Public Shared Function Create(name As String, recipe As Recipe) As Project
        Dim stem = Fmt.SafeName(name), d = Path.Combine(Paths.Projects, stem), n = 2
        Do While Directory.Exists(d)
            d = Path.Combine(Paths.Projects, $"{stem} {n}")
            n += 1
        Loop
        Dim p As New Project With {.Name = Path.GetFileName(d), .Recipe = recipe.Copy(), ._dir = d}
        Directory.CreateDirectory(p.Photos)
        p.Save()
        Return p
    End Function

    Public Shared Function Open(dir As String) As Project
        Dim p = JsonSerializer.Deserialize(Of Project)(File.ReadAllText(Path.Combine(dir, "project.json")))
        p._dir = dir
        If p.Recipe Is Nothing Then p.Recipe = New Recipe
        p.Recipe.Fix()
        p.Name = Path.GetFileName(dir)
        Directory.CreateDirectory(p.Photos)
        Return p
    End Function

    Public Shared Function Everything() As List(Of String)
        Return Directory.GetDirectories(Paths.Projects).Where(Function(d) File.Exists(Path.Combine(d, "project.json"))).OrderByDescending(Function(d) File.GetLastWriteTime(Path.Combine(d, "project.json"))).ToList()
    End Function

    Public Sub Save()
        JsonFile.Save(Path.Combine(_dir, "project.json"), Me)
    End Sub

    Public Function PhotoFiles() As String()
        Return Directory.GetFiles(Photos).Where(Function(f) Pictures.IsPhoto(f)).OrderBy(Function(f) f, StringComparer.OrdinalIgnoreCase).ToArray()
    End Function
End Class

''' <summary>Paths that programs without Unicode support can open.</summary>
Public Module Latin
    Private Declare Unicode Function GetShortPathNameW Lib "kernel32" (path As String, buffer As Text.StringBuilder, size As Integer) As Integer

    Public Function IsLatin(path As String) As Boolean
        Return path.All(Function(c) AscW(c) >= 32 AndAlso AscW(c) < 127)
    End Function

    Public Function Folder(dir As String) As String
        If IsLatin(dir) Then Return dir
        If OperatingSystem.IsWindows() Then
            Directory.CreateDirectory(dir)
            Dim b As New Text.StringBuilder(1024)
            If GetShortPathNameW(dir, b, b.Capacity) > 0 AndAlso IsLatin(b.ToString()) Then Return b.ToString()
        End If
        Throw New IOException(Lang.T("Τα εργαλεία 3D δεν ανοίγουν φακέλους με ελληνικά ή άλλα μη λατινικά γράμματα. Μετακίνησε όλο τον φάκελο του ShapeWalk κάπου με λατινικά μόνο γράμματα, για παράδειγμα στο C:\ShapeWalk.", "The 3D tools can't open folders with letters that are not Latin. Move the whole ShapeWalk folder to a place with Latin letters only, for example C:\ShapeWalk."))
    End Function
End Module
