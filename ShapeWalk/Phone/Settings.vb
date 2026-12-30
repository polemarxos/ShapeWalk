Option Strict On
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Text.Json

Namespace Phone

    ''' <summary>A device the user has connected with this one.</summary>
    Public Class Peer
        Public Property Id As String = ""
        Public Property Name As String = ""
        ''' <summary>"windows" or "android".</summary>
        Public Property Kind As String = ""
        ''' <summary>Last address where this device proved who it is.</summary>
        Public Property Ip As String = ""
        Public Property Port As Integer = 0
        Public Property Added As DateTime = DateTime.Now
    End Class

    ''' <summary>Settings of the app. The device key is not here (key.dat, encrypted by Windows for this user).</summary>
    Public Class AppSettings
        Public Property Name As String = Environment.MachineName
        ''' <summary>"en", "el" or "" = like Windows.</summary>
        Public Property Language As String = ""
        ''' <summary>Where received files go. Empty until the user has chosen.</summary>
        Public Property SaveFolder As String = ""
        Public Property AskBefore As Boolean = False
        Public Property KeepNextToClock As Boolean = False
        Public Property CheckUpdates As Boolean = True
        Public Property SendToMenu As Boolean = True
        Public Property Peers As New List(Of Peer)

        Private Shared ReadOnly Gate As New Object()
        Private Shared _current As AppSettings
        Public Shared Property Current As AppSettings
            Get
                SyncLock Gate
                    If _current Is Nothing Then _current = Load(DefaultFile())
                    Return _current
                End SyncLock
            End Get
            Set(value As AppSettings)
                _current = value
            End Set
        End Property

        Private _file As String
        Private Shared Function DefaultFile() As String
            Return Path.Combine(AppPaths.DataFolder(), "settings.json")
        End Function

        Public Shared Function SuggestedFolder() As String
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "ShapeWalk")
        End Function

        Public Shared Function Load(file As String) As AppSettings
            Dim s As AppSettings = Nothing
            Try
                If IO.File.Exists(file) Then s = JsonSerializer.Deserialize(Of AppSettings)(IO.File.ReadAllText(file))
            Catch ex As Exception
                Log.Write("Settings could not be read, using defaults", ex)
            End Try
            If s Is Nothing Then s = New AppSettings()
            If s.Peers Is Nothing Then s.Peers = New List(Of Peer)
            s.Peers.RemoveAll(Function(x) x Is Nothing OrElse x.Id Is Nothing OrElse x.Id.Length <> 64)
            s.SaveFolder = If(s.SaveFolder, "")
            s.Language = If(s.Language, "")
            s.Name = Names.DeviceName(s.Name)
            s._file = file
            Return s
        End Function

        Public Sub Save()
            Try
                SyncLock Gate
                    Dim f As String = If(_file, DefaultFile())
                    ' written next to the old one and then swapped, so a crash can't leave half a file
                    IO.File.WriteAllText(f & ".new", JsonSerializer.Serialize(Me, New JsonSerializerOptions With {.WriteIndented = True}))
                    IO.File.Move(f & ".new", f, True)
                End SyncLock
            Catch ex As Exception
                Log.Write("Settings could not be saved", ex)
            End Try
        End Sub

        Public Function PeerList() As List(Of Peer)
            SyncLock Peers
                Return Peers.ToList()
            End SyncLock
        End Function

        Public Function FindPeer(id As String) As Peer
            SyncLock Peers
                Return Peers.Find(Function(x) x.Id = id)
            End SyncLock
        End Function
    End Class

    ''' <summary>English or Greek text.</summary>
    Public Module Lang
        Public Property Greek As Boolean

        Public Sub Use(language As String)
            Greek = If(language = "", Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName = "el", language = "el")
        End Sub

        Public Function L(en As String, el As String) As String
            Return If(Greek, el, en)
        End Function

        ''' <summary>An error code in words for the user.</summary>
        Public Function Explain(code As String) As String
            Select Case code
                Case "offline" : Return L("The other device didn't answer. Open ShapeWalk there, and check that both are on the same Wi-Fi.", "Η άλλη συσκευή δεν απάντησε. Άνοιξε εκεί το ShapeWalk και έλεγξε ότι είστε στο ίδιο Wi-Fi.")
                Case "lost" : Return L("The connection was lost and didn't come back.", "Η σύνδεση χάθηκε και δεν επανήλθε.")
                Case "identity" : Return L("A different device answered, so the connection was stopped for your safety.", "Απάντησε άλλη συσκευή, οπότε η σύνδεση σταμάτησε για την ασφάλειά σου.")
                Case "unpaired" : Return L("The other device no longer has this one in its list. Connect them again with Add device.", "Η άλλη συσκευή δεν έχει πια αυτή στη λίστα της. Σύνδεσέ τες ξανά από την Προσθήκη συσκευής.")
                Case "refused" : Return L("The other side declined.", "Η άλλη πλευρά αρνήθηκε.")
                Case "space" : Return L("There isn't enough free space there.", "Δεν υπάρχει αρκετός ελεύθερος χώρος εκεί.")
                Case "folder" : Return L("The folder for received files can't be used. Choose another one in Settings.", "Ο φάκελος για τα αρχεία που λαμβάνεις δεν μπορεί να χρησιμοποιηθεί. Διάλεξε άλλον στις Ρυθμίσεις.")
                Case "theirfolder" : Return L("The other device can't write to the folder it saves in.", "Η άλλη συσκευή δεν μπορεί να γράψει στον φάκελο αποθήκευσής της.")
                Case "closed" : Return L("Open Add device on the other device too, and try again.", "Άνοιξε την Προσθήκη συσκευής και στην άλλη συσκευή και δοκίμασε ξανά.")
                Case "token" : Return L("This QR code is no longer valid. Scan the new one.", "Αυτό το QR δεν ισχύει πια. Σκάναρε το καινούργιο.")
                Case "busy" : Return L("The other device is busy with another request.", "Η άλλη συσκευή είναι απασχολημένη με άλλο αίτημα.")
                Case "version" : Return L("The two devices have versions of ShapeWalk that don't match. Update both.", "Οι δύο συσκευές έχουν εκδόσεις του ShapeWalk που δεν ταιριάζουν. Ενημέρωσέ τες και τις δύο.")
                Case "nofiles" : Return L("There was nothing that could be read.", "Δεν υπήρχε τίποτα που να διαβάζεται.")
                Case "cancel" : Return L("Cancelled", "Ακυρώθηκε")
                Case Else : Return L("Something went wrong with the connection.", "Κάτι πήγε στραβά με τη σύνδεση.")
            End Select
        End Function
    End Module

End Namespace
