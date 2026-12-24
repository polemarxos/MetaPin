Imports System.IO
Imports System.Text.Json
Imports System.Threading.Tasks

Public Enum EditStatus
    Changed
    Same
    Copied
    NotSupported
    Failed
End Enum

Public Class EditResult
    Public Property Source As String
    Public Property Output As String
    Public Property Status As EditStatus
    Public Property Detail As String = ""
    ''' <summary>The location was removed, but the file still holds some (a GPS track inside the video, maker notes).</summary>
    Public Property Leftover As Boolean
    Public Property HistoryId As Long
    Public Property CanUndo As Boolean

    Public ReadOnly Property Ok As Boolean
        Get
            Return Status = EditStatus.Changed OrElse Status = EditStatus.Same OrElse Status = EditStatus.Copied
        End Get
    End Property
End Class

Public Class HistoryEntry
    Public Property Id As Long
    Public Property Time As DateTime
    Public Property File As String = ""
    Public Property Action As String = ""
    Public Property Detail As String = ""
    Public Property Backup As String = ""
    Public Property Copy As Boolean
    Public Property Undone As Boolean
End Class

''' <summary>The list of changes and the originals kept for undo.</summary>
Public Class History
    Private Const Max As Integer = 1000
    Private ReadOnly _gate As New Object
    Private _list As List(Of HistoryEntry)

    Private Shared Function FileName() As String
        Return Path.Combine(Paths.BaseDir, "history.json")
    End Function

    Private Function Items() As List(Of HistoryEntry)
        If _list Is Nothing Then
            Try
                If File.Exists(FileName()) Then _list = JsonSerializer.Deserialize(Of List(Of HistoryEntry))(File.ReadAllText(FileName()))
            Catch ex As Exception
                Log.Write("Could not read the history", ex)
            End Try
            If _list Is Nothing Then _list = New List(Of HistoryEntry)
        End If
        Return _list
    End Function

    ''' <summary>Newest first.</summary>
    Public Function All() As List(Of HistoryEntry)
        SyncLock _gate
            Return Items().OrderByDescending(Function(e) e.Id).ToList()
        End SyncLock
    End Function

    Public Function Find(id As Long) As HistoryEntry
        SyncLock _gate
            Return Items().FirstOrDefault(Function(e) e.Id = id)
        End SyncLock
    End Function

    Private Sub Save()
        File.WriteAllText(FileName() & ".tmp", JsonSerializer.Serialize(_list))
        File.Move(FileName() & ".tmp", FileName(), True)
    End Sub

    Public Function Add(e As HistoryEntry) As Long
        SyncLock _gate
            Dim l = Items()
            e.Id = Math.Max(DateTime.UtcNow.Ticks, If(l.Count = 0, 0, l.Max(Function(x) x.Id) + 1))
            l.Add(e)
            Do While l.Count > Max
                DeleteBackup(l(0))
                l.RemoveAt(0)
            Loop
            Save()
            Return e.Id
        End SyncLock
    End Function

    Public Shared Function BackupPath(e As HistoryEntry) As String
        If e.Backup = "" Then Return ""
        Dim f = Path.Combine(Paths.Backups, Path.GetFileName(e.Backup))
        Return If(File.Exists(f), f, "")
    End Function

    Private Shared Sub DeleteBackup(e As HistoryEntry)
        Try
            Dim f = BackupPath(e)
            If f <> "" Then File.Delete(f)
            e.Backup = ""
        Catch ex As Exception
            Log.Write("Could not delete a backup", ex)
        End Try
    End Sub

    ''' <summary>Can this change be taken back? Only the newest one of a file, or a later change would be lost with it.</summary>
    Public Function CanUndo(e As HistoryEntry) As Boolean
        If e.Undone OrElse e.Copy OrElse BackupPath(e) = "" Then Return False
        SyncLock _gate
            Return Not Items().Any(Function(x) x.Id > e.Id AndAlso Not x.Undone AndAlso Not x.Copy AndAlso x.File.Equals(e.File, StringComparison.OrdinalIgnoreCase))
        End SyncLock
    End Function

    ''' <summary>Puts the original back.</summary>
    Public Sub Undo(id As Long)
        Dim e = Find(id)
        If e Is Nothing OrElse Not CanUndo(e) OrElse Not File.Exists(e.File) Then Throw New IOException(Lang.T("Δεν έγινε αναίρεση: λείπει το αρχείο ή το αντίγραφό του", "Couldn't undo: the file or its backup is gone"))
        Dim tmp = Files.TempNextTo(e.File)
        Try
            File.Copy(BackupPath(e), tmp)
            Files.Swap(tmp, e.File, File.GetLastWriteTimeUtc(BackupPath(e)))
        Catch
            Files.TryDelete(tmp)
            Throw
        End Try
        SyncLock _gate
            e.Undone = True
            DeleteBackup(e)
            Save()
        End SyncLock
    End Sub

    Public Function BackupBytes() As Long
        Return New DirectoryInfo(Paths.Backups).EnumerateFiles().Sum(Function(f) f.Length)
    End Function

    Public Sub Clear()
        SyncLock _gate
            For Each e In Items() : DeleteBackup(e) : Next
            Items().Clear()
            Save()
        End SyncLock
    End Sub

    Public Sub DeleteBackups()
        SyncLock _gate
            For Each e In Items() : DeleteBackup(e) : Next
            Save()
        End SyncLock
    End Sub

    ''' <summary>Deletes backups older than the chosen number of days, and files no entry knows.</summary>
    Public Sub CleanUp(days As Integer)
        SyncLock _gate
            If days > 0 Then
                For Each e In Items().Where(Function(x) x.Backup <> "" AndAlso x.Time < DateTime.Now.AddDays(-days)) : DeleteBackup(e) : Next
                Save()
            End If
            ' nothing is deleted by name when the list could not be read
            If Items().Count = 0 Then Return
            Dim known = Items().Select(Function(x) x.Backup).ToHashSet(StringComparer.OrdinalIgnoreCase)
            For Each f In Directory.GetFiles(Paths.Backups, "*.bak")
                If Not known.Contains(Path.GetFileName(f)) AndAlso File.GetCreationTime(f) < DateTime.Now.AddDays(-1) Then Files.TryDelete(f)
            Next
        End SyncLock
    End Sub
End Class

Public NotInheritable Class Files
    ''' <summary>A new hidden-looking name in the same folder, so the swap at the end is instant.</summary>
    Public Shared Function TempNextTo(file As String) As String
        Return Path.Combine(Path.GetDirectoryName(file), "~metapin-" & Guid.NewGuid().ToString("N").Substring(0, 12) & Path.GetExtension(file))
    End Function

    Public Shared Sub TryDelete(file As String)
        Try
            If IO.File.Exists(file) Then IO.File.Delete(file)
        Catch
        End Try
    End Sub

    ''' <summary>Puts fresh in the place of target. The target keeps its creation date and permissions; written is its new "modified" date.</summary>
    Public Shared Sub Swap(fresh As String, target As String, written As DateTime)
        Dim created = File.GetCreationTimeUtc(target)
        Try
            File.Replace(fresh, target, Nothing, True)
        Catch ex As Exception When TypeOf ex Is PlatformNotSupportedException OrElse (TypeOf ex Is IOException AndAlso File.Exists(fresh) AndAlso File.Exists(target))
            ' some network and memory-card file systems have no replace
            File.Move(fresh, target, True)
        End Try
        Try
            File.SetCreationTimeUtc(target, created)
            File.SetLastWriteTimeUtc(target, written)
        Catch
        End Try
    End Sub

    ''' <summary>"photo_MetaPin.jpg", or with a number when that exists.</summary>
    Public Shared Function CopyName(file As String, Optional folder As String = Nothing, Optional suffix As String = "_MetaPin") As String
        Dim dir = If(folder, Path.GetDirectoryName(file)), name = Path.GetFileNameWithoutExtension(file), ext = Path.GetExtension(file)
        Dim f = Path.Combine(dir, name & suffix & ext), n = 2
        Do While IO.File.Exists(f)
            f = Path.Combine(dir, $"{name}{suffix}{If(suffix = "", "_", "")}{n}{ext}")
            n += 1
        Loop
        Return f
    End Function
End Class

''' <summary>Applies edits: writes a new file, checks it, keeps the original for undo and only then swaps them.</summary>
Public Class Editor
    Private ReadOnly _writer As MetaWriter
    Public ReadOnly Property History As History

    Public Sub New(tool As ExifTool, history As History)
        _writer = New MetaWriter(tool)
        Me.History = history
    End Sub

    Public Async Function ApplyAsync(file As String, edit As MetaEdit, asCopy As Boolean, settings As AppSettings) As Task(Of EditResult)
        Dim res As New EditResult With {.Source = file, .Output = file}
        Dim format = MediaFormat.ForFile(file)
        Dim tmp = ""
        Try
            If format Is Nothing OrElse Not IO.File.Exists(file) Then Throw New FileNotFoundException(Lang.T("Το αρχείο δεν υπάρχει πια", "The file is gone"))
            If Not asCopy AndAlso (IO.File.GetAttributes(file) And FileAttributes.ReadOnly) <> 0 Then Throw New IOException(Lang.T("Το αρχείο είναι μόνο για ανάγνωση", "The file is read-only"))
            tmp = Files.TempNextTo(file)
            Dim written = IO.File.GetLastWriteTimeUtc(file)
            If Await _writer.WriteAsync(file, format, edit, tmp).ConfigureAwait(False) = WriteOutcome.Same Then
                res.Status = EditStatus.Same
                Return res
            End If
            If edit.Gps = GpsAction.Remove Then res.Leftover = Await _writer.LeftoverLocationAsync(tmp).ConfigureAwait(False)
            Dim entry As New HistoryEntry With {.Time = DateTime.Now, .Action = edit.ActionName(), .Detail = edit.Detail(), .Copy = asCopy}
            If asCopy Then
                Dim target = Files.CopyName(file)
                IO.File.Move(tmp, target)
                IO.File.SetLastWriteTimeUtc(target, written)
                res.Output = target
                res.Status = EditStatus.Copied
            Else
                If settings.Backups AndAlso (settings.BackupMaxMb = 0 OrElse New FileInfo(file).Length <= settings.BackupMaxMb * 1024L * 1024L) Then
                    entry.Backup = DateTime.Now.ToString("yyyyMMdd-HHmmss", Globalization.CultureInfo.InvariantCulture) & "-" & Guid.NewGuid().ToString("N").Substring(0, 8) & ".bak"
                    Dim b = Path.Combine(Paths.Backups, entry.Backup)
                    Try
                        IO.File.Copy(file, b)
                        IO.File.SetLastWriteTimeUtc(b, written)
                    Catch
                        Files.TryDelete(b)
                        Throw
                    End Try
                End If
                Files.Swap(tmp, file, written)
                res.Status = EditStatus.Changed
            End If
            entry.File = res.Output
            Try
                res.HistoryId = History.Add(entry)
                res.CanUndo = entry.Backup <> ""
            Catch ex As Exception
                Log.Write("Could not save the history", ex)
            End Try
        Catch ex As NotSupportedException
            res.Status = EditStatus.NotSupported
            res.Detail = ex.Message
        Catch ex As UnauthorizedAccessException
            res.Status = EditStatus.Failed
            res.Detail = Lang.T("Δεν υπάρχει άδεια για αλλαγή αυτού του αρχείου", "No permission to change this file")
        Catch ex As Exception
            Log.Write("Edit failed: " & Path.GetFileName(file), ex)
            res.Status = EditStatus.Failed
            res.Detail = ex.Message
        Finally
            If tmp <> "" Then Files.TryDelete(tmp)
        End Try
        Return res
    End Function

    ''' <summary>A copy without the location (or without any metadata) in another folder. The original stays as it is.</summary>
    Public Async Function CleanCopyAsync(file As String, folder As String, everything As Boolean) As Task(Of EditResult)
        Dim res As New EditResult With {.Source = file}
        Dim format = MediaFormat.ForFile(file)
        Dim target = Files.CopyName(file, folder, "")
        Try
            Dim r = Await _writer.WriteAsync(file, format, If(everything, New MetaEdit With {.StripAll = True}, MetaEdit.NoLocation()), target).ConfigureAwait(False)
            If r = WriteOutcome.Same Then IO.File.Copy(file, target)
            res.Leftover = Await _writer.LeftoverLocationAsync(target).ConfigureAwait(False)
            res.Output = target
            res.Status = EditStatus.Copied
        Catch ex As NotSupportedException
            res.Status = EditStatus.NotSupported
            res.Detail = ex.Message
        Catch ex As Exception
            Log.Write("Clean copy failed", ex)
            res.Status = EditStatus.Failed
            res.Detail = ex.Message
        End Try
        Return res
    End Function
End Class
