Option Strict On

Namespace Phone
    ''' <summary>The connection with the phone keeps its key and its list of phones here, next to ShapeWalk.exe.</summary>
    Public Module AppPaths
        Public Property OverrideFolder As String
        Public Function DataFolder() As String
            Dim d = If(OverrideFolder, IO.Path.Combine(ShapeWalk.Paths.BaseDir, "phone"))
            IO.Directory.CreateDirectory(d)
            Return d
        End Function
    End Module

    ''' <summary>Everything goes into ShapeWalk's own log.</summary>
    Public Module Log
        Public Sub Write(message As String, Optional ex As Exception = Nothing)
            ShapeWalk.Log.Write("Phone: " & message, ex)
        End Sub
    End Module
End Namespace
