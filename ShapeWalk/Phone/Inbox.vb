Option Strict On
Imports System.IO
Imports System.Linq
Imports System.Text.Json.Nodes

Namespace Phone
    ''' <summary>Turns what a phone sent into a model of its own. The phone sends scan.json last, so a folder that has it is complete.</summary>
    Public Module Inbox
        Public Const Marker As String = "scan.json"

        Public ReadOnly Property Folder As String
            Get
                Return Path.Combine(ShapeWalk.Paths.BaseDir, "phone", "incoming")
            End Get
        End Property

        ''' <summary>Complete scans that are not a model yet, oldest first.</summary>
        Public Function Waiting() As List(Of String)
            If Not Directory.Exists(Folder) Then Return New List(Of String)
            Return Directory.GetDirectories(Folder).Where(Function(d) File.Exists(Path.Combine(d, Marker))).OrderBy(Function(d) File.GetLastWriteTimeUtc(Path.Combine(d, Marker))).ToList()
        End Function

        ''' <summary>Removes what was left half way when the app closed.</summary>
        Public Sub Sweep()
            If Not Directory.Exists(Folder) Then Return
            For Each d In Directory.GetDirectories(Folder).Where(Function(x) Not File.Exists(Path.Combine(x, Marker)) AndAlso Path.GetFileName(x) <> Incoming.TempName)
                Try
                    Directory.Delete(d, True)
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                    Log.Write("A half received folder stayed", ex)
                End Try
            Next
        End Sub

        ''' <summary>Makes the model. The videos stay behind for the caller, who takes the pictures out and then calls Finish.</summary>
        Public Function Take(dir As String, usual As Recipe, ByRef videos As String()) As Project
            Dim r = usual.Copy(), name = Path.GetFileName(dir)
            Try
                Dim o = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, Marker))).AsObject()
                r.Subject = If(CStr(o("subject")), r.Subject)
                r.Turntable = CBool(If(o("turntable"), False))
                r.RemoveBackground = r.Subject = "object" OrElse r.Subject = "person"
                If CStr(o("name")) <> "" Then name = CStr(o("name"))
            Catch ex As Exception
                Log.Write("scan.json could not be read", ex)
            End Try
            r.Fix()
            Dim p = Project.Create(name, r)
            For Each f In Directory.GetFiles(dir).Where(AddressOf Pictures.IsPhoto).OrderBy(Function(x) x, StringComparer.OrdinalIgnoreCase)
                File.Move(f, Path.Combine(p.Photos, Path.GetFileName(f)), True)
            Next
            videos = Directory.GetFiles(dir).Where(AddressOf Pictures.IsVideo).OrderBy(Function(x) x, StringComparer.OrdinalIgnoreCase).ToArray()
            Return p
        End Function

        Public Sub Finish(dir As String)
            Try
                Directory.Delete(dir, True)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                Log.Write("A received folder stayed", ex)
                Try
                    File.Delete(Path.Combine(dir, Marker))        ' at least it does not come again
                Catch x As Exception When TypeOf x Is IOException OrElse TypeOf x Is UnauthorizedAccessException
                End Try
            End Try
        End Sub
    End Module
End Namespace
