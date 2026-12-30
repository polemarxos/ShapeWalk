Imports System.IO
Imports System.Threading
Imports System.Windows.Forms

Public Module Program
    Friend SelfTest As String
    Friend RestartAfterExit As Boolean

    <STAThread>
    Public Function Main(args As String()) As Integer
        If args.FirstOrDefault() = "--allow-firewall" Then Return FirewallRules.AllowFirewall()      ' the administrator part of the button in the phone window
        If args.FirstOrDefault() = "--self-update" Then Return Updater.Now_()          ' the update test
        Application.SetHighDpiMode(HighDpiMode.SystemAware)
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException)
        AddHandler Application.ThreadException, Sub(s, e)
                                                    Log.Write("Unexpected error", e.Exception)
                                                    If SelfTest IsNot Nothing Then Environment.Exit(3)
                                                    MsgDialog.Fail(Nothing, Lang.T("Απρόσμενο σφάλμα", "Unexpected error"), e.Exception.Message & vbCrLf & vbCrLf & Lang.T("Λεπτομέρειες: ", "Details: ") & Log.FilePath)
                                                End Sub
        AddHandler AppDomain.CurrentDomain.UnhandledException, Sub(s, e) Log.Write("Unexpected error in the background", TryCast(e.ExceptionObject, Exception))
        ' the engines are programs of their own and must not go on alone
        AddHandler AppDomain.CurrentDomain.ProcessExit, Sub() Runner.StopAll()

        Dim name = "ShapeWalk-" & Convert.ToHexString(Security.Cryptography.SHA256.HashData(Text.Encoding.UTF8.GetBytes(Paths.BaseDir.ToLowerInvariant()))).Substring(0, 16)
        Using one As New Mutex(False, name)
            Dim mine = False
            Try
                mine = one.WaitOne(TimeSpan.FromSeconds(If(args.Contains("--updated"), 15, 1)))
            Catch ex As AbandonedMutexException
                mine = True
            End Try
            Dim settings = AppSettings.Load()
            Lang.Greek = If(settings.Language = "", Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName = "el", settings.Language = "el")
            Theme.Dark = settings.Dark
            If Not mine Then
                MsgDialog.Info(Nothing, Lang.T("Το ShapeWalk είναι ήδη ανοιχτό", "ShapeWalk is already open"), Lang.T("Κοίτα στη γραμμή εργασιών.", "Look in the taskbar."))
                Return 1
            End If
            Updater.RemoveOld()
            Log.Write($"ShapeWalk {GetType(Program).Assembly.GetName().Version.ToString(3)} on {Environment.OSVersion.VersionString}, {Environment.ProcessorCount} threads, " & String.Join(", ", Gpu.List().Select(Function(g) $"{g.Name} {g.VramGb:0.#} GB")))
            If Paths.IsFallback Then MsgDialog.Info(Nothing, Lang.T("Ο φάκελος δεν επιτρέπει εγγραφή", "This folder can't be written to"), Lang.T("Βάλε το ShapeWalk σε έναν δικό σου φάκελο, για να μένουν όλα μαζί. Τώρα τα αρχεία πάνε στο ", "Put ShapeWalk in a folder of your own, so that everything stays together. For now the files go to ") & Paths.BaseDir)
            Dim t = Array.IndexOf(args, "--selftest")
            If t >= 0 AndAlso t + 2 < args.Length Then
                SelfTest = Path.GetFullPath(args(t + 1))
                Return Tester.Run(SelfTest, Path.GetFullPath(args(t + 2)), args.Skip(t + 3).ToArray())
            End If
            Do
                Dim again = False
                Using f As New MainForm(settings)
                    Application.Run(f)
                    again = f.Rebuild
                End Using
                If Not again Then Exit Do
                Lang.Greek = settings.Language <> "en"
                Theme.Dark = settings.Dark
            Loop
            Runner.StopAll()
            one.ReleaseMutex()
        End Using
        If RestartAfterExit Then Process.Start(New ProcessStartInfo(Environment.ProcessPath, "--updated") With {.UseShellExecute = False})?.Dispose()
        Return 0
    End Function
End Module
