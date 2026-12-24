Imports System.IO
Imports System.IO.Compression
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text.Json
Imports System.Threading.Tasks

Public Class UpdateInfo
    Public Property Version As Version
    Public Property Notes As String = ""
    Public Property ZipUrl As String = ""
    Public Property SumsUrl As String = ""
End Class

''' <summary>
''' Self-update from GitHub Releases. Always takes the small portable zip by its exact name (never the installer), checks
''' it against SHA256SUMS.txt, then swaps the exe and the tools folder.
''' </summary>
Public Module Updater
    Private Const Repo As String = "polemarxos/MetaPin"
    Private Const ZipName As String = "MetaPin-win-x64.zip"

    Public Function Current() As Version
        Return GetType(Updater).Assembly.GetName().Version
    End Function

    Private Function Client() As HttpClient
        Dim c As New HttpClient With {.Timeout = TimeSpan.FromMinutes(10)}
        c.DefaultRequestHeaders.UserAgent.ParseAdd("MetaPin/" & Current().ToString(3))
        Return c
    End Function

    ''' <summary>The newer release, or Nothing.</summary>
    Public Async Function CheckAsync() As Task(Of UpdateInfo)
        Using c = Client()
            c.Timeout = TimeSpan.FromSeconds(20)
            Using r = Await c.GetAsync("https://api.github.com/repos/" & Repo & "/releases/latest")
                If r.StatusCode = Net.HttpStatusCode.NotFound Then Return Nothing      ' no release yet
                r.EnsureSuccessStatusCode()
                Using doc = JsonDocument.Parse(Await r.Content.ReadAsStringAsync())
                    Dim root = doc.RootElement
                    Dim info As New UpdateInfo With {.Version = UpdateLogic.ParseVersion(root.GetProperty("tag_name").GetString()), .Notes = If(root.GetProperty("body").GetString(), "")}
                    Dim cut = info.Notes.IndexOf(vbLf & "---")
                    If cut > 0 Then info.Notes = info.Notes.Substring(0, cut)
                    info.Notes = info.Notes.Trim()
                    Dim prefix = "https://github.com/" & Repo & "/releases/download/"
                    For Each a In root.GetProperty("assets").EnumerateArray()
                        Dim name = a.GetProperty("name").GetString(), url = a.GetProperty("browser_download_url").GetString()
                        If Not url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) Then Continue For
                        If name = ZipName Then info.ZipUrl = url
                        If name = "SHA256SUMS.txt" Then info.SumsUrl = url
                    Next
                    Return If(info.ZipUrl <> "" AndAlso info.SumsUrl <> "" AndAlso UpdateLogic.IsNewer(info.Version, Current()), info, Nothing)
                End Using
            End Using
        End Using
    End Function

    ''' <summary>Downloads the update next to the app. Finish puts it in place when the window has closed.</summary>
    Public Async Function DownloadAsync(info As UpdateInfo) As Task
        Dim dir = Paths.ExeDir, fresh = Path.Combine(dir, "update.new")
        Using c = Client()
            Dim expected = UpdateLogic.HashFromSums(Await c.GetStringAsync(info.SumsUrl), ZipName)
            Dim data = Await c.GetByteArrayAsync(info.ZipUrl)
            If expected = "" OrElse Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant() <> expected Then Throw New InvalidDataException(Lang.T("Η ενημέρωση δεν πέρασε τον έλεγχο γνησιότητας.", "The update did not pass the checksum check."))
            If Directory.Exists(fresh) Then Directory.Delete(fresh, True)
            Await Task.Run(Sub()
                               Using z As New ZipArchive(New MemoryStream(data))
                                   z.ExtractToDirectory(fresh)
                               End Using
                           End Sub)
        End Using
        If Not File.Exists(Path.Combine(fresh, "MetaPin.exe")) OrElse Not Directory.Exists(Path.Combine(fresh, "tools")) Then Throw New InvalidDataException("The update is not complete.")
        Pending = True
    End Function

    ''' <summary>An update waits in the update.new folder.</summary>
    Public Property Pending As Boolean

    ''' <summary>Swaps the files and starts the new version. A running exe can be renamed but not overwritten.</summary>
    Public Sub Finish()
        Dim dir = Paths.ExeDir, fresh = Path.Combine(dir, "update.new"), exe = Environment.ProcessPath, tools = Path.Combine(dir, "tools")
        Dim step1 = False, step2 = False
        Try
            If Directory.Exists(tools & ".old") Then Directory.Delete(tools & ".old", True)
            If Directory.Exists(tools) Then MoveSoon(tools, tools & ".old") : step1 = True
            File.Move(exe, exe & ".old", True) : step2 = True
            Directory.Move(Path.Combine(fresh, "tools"), tools)
            File.Move(Path.Combine(fresh, "MetaPin.exe"), exe)
        Catch ex As Exception
            Log.Write("Update", ex)
            If step2 AndAlso Not File.Exists(exe) Then File.Move(exe & ".old", exe)
            If step1 Then
                If Directory.Exists(tools) Then Directory.Delete(tools, True)
                Directory.Move(tools & ".old", tools)
            End If
        End Try
        Process.Start(New ProcessStartInfo(exe, "--updated") With {.UseShellExecute = False})?.Dispose()
    End Sub

    ''' <summary>ExifTool needs a moment to end after the window closes.</summary>
    Private Sub MoveSoon(from As String, target As String)
        For i = 1 To 20
            Try
                Directory.Move(from, target)
                Return
            Catch ex As IOException When i < 20
                Threading.Thread.Sleep(250)
            Catch ex As UnauthorizedAccessException When i < 20
                Threading.Thread.Sleep(250)
            End Try
        Next
    End Sub

    Public Sub RemoveOld()
        For Each p In {Environment.ProcessPath & ".old", Path.Combine(Paths.ExeDir, "tools.old"), Path.Combine(Paths.ExeDir, "update.new")}
            Try
                If File.Exists(p) Then File.Delete(p)
                If Directory.Exists(p) Then Directory.Delete(p, True)
            Catch
                ' still closing: it is removed at the next start
            End Try
        Next
    End Sub
End Module
