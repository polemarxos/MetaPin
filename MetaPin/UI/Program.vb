Imports System.Runtime.InteropServices
Imports System.Windows.Forms

' every DllImport of this program looks only in the Windows system folder
<Assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)>

Public Module Program
    Friend SelfTest As String

    <STAThread>
    Public Function Main(args As String()) As Integer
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

        Dim i = Array.IndexOf(args, "--selftest")
        If i >= 0 AndAlso i + 2 < args.Length Then
            SelfTest = args(i + 1)
            Return Tester.Run(args(i + 1), args(i + 2))
        End If

        ' the automatic test of the self-update: takes the newest release without asking
        If args.Contains("--update-now") Then
            Dim info = Threading.Tasks.Task.Run(Function() Updater.CheckAsync()).GetAwaiter().GetResult()
            If info Is Nothing Then Return 4
            Threading.Tasks.Task.Run(Function() Updater.DownloadAsync(info)).GetAwaiter().GetResult()
            Updater.Finish()
            Return 0
        End If

        Dim settings = AppSettings.Load()
        Dim files = args.Where(Function(a) Not a.StartsWith("--")).ToArray()
        ' one window per folder: two copies would write over each other's history
        Dim name = "MetaPin-" & Convert.ToHexString(Security.Cryptography.SHA256.HashData(Text.Encoding.UTF8.GetBytes(Paths.BaseDir.ToLowerInvariant()))).Substring(0, 16)
        Using one As New Threading.Mutex(False, name)
            Dim mine = False
            Try
                mine = one.WaitOne(TimeSpan.FromSeconds(If(args.Contains("--updated"), 15, 1)))
            Catch ex As Threading.AbandonedMutexException
                mine = True
            End Try
            If Not mine Then
                Dress(settings)
                MsgDialog.Info(Nothing, Lang.T("Το MetaPin είναι ήδη ανοιχτό", "MetaPin is already open"), Lang.T("Σύρε τα αρχεία στο παράθυρό του.", "Drag the files into its window."))
                Return 1
            End If
            RunWindows(settings, files)
            one.ReleaseMutex()
        End Using
        If Updater.Pending Then Updater.Finish()
        Return 0
    End Function

    Private Sub RunWindows(settings As AppSettings, files As String())
        Dim again = False
        Do
            Dress(settings)
            Using f As New MainForm(settings) With {.Rebuilt = again}
                Dim give = files
                If give.Length > 0 Then AddHandler f.Shown, Sub() f.BeginInvoke(Sub() f.AddPaths(give))
                Application.Run(f)
                again = f.Rebuild
                files = f.OpenedPaths()
            End Using
            If Not again Then Exit Do
        Loop
    End Sub

    ''' <summary>Language and colours from the settings, or like Windows.</summary>
    Private Sub Dress(s As AppSettings)
        Lang.Greek = If(s.Language = "", Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName = "el" OrElse Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName = "el", s.Language = "el")
        Dim dark = s.Theme = "dark"
        If s.Theme = "" Then
            Try
                Dim v = Microsoft.Win32.Registry.GetValue("HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1)
                dark = v IsNot Nothing AndAlso Convert.ToInt32(v) = 0
            Catch
            End Try
        End If
        Theme.Dark = dark
    End Sub
End Module
