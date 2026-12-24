Imports System.IO
Imports System.Text
Imports System.Text.Json
Imports System.Threading
Imports System.Threading.Tasks

Public Class ExifToolException
    Inherits Exception
    Public Sub New(message As String)
        MyBase.New(message)
    End Sub
End Class

''' <summary>
''' One running ExifTool that takes command after command (starting it takes about a second, so it stays open).
''' Arguments go through stdin in UTF-8, so any file name works.
''' </summary>
Public NotInheritable Class ExifTool
    Implements IDisposable

    Public Structure Reply
        Public Out As Byte()
        Public Err As String
        Public Function Text() As String
            Return Encoding.UTF8.GetString(Out)
        End Function
    End Structure

    ''' <summary>Program and first arguments (the tests use the Perl version).</summary>
    Public Shared Property Command As String() = Nothing

    Private _proc As Process
    Private _number As Integer
    Private ReadOnly _gate As New SemaphoreSlim(1, 1)
    Private ReadOnly _err As New StringBuilder
    Private _errDone As TaskCompletionSource
    Private _errMark As String
    Private _disposed As Boolean

    Private Sub Start()
        Dim cmd = If(Command, {Paths.ExifTool})
        If Command Is Nothing AndAlso Not File.Exists(cmd(0)) Then
            Throw New ExifToolException(Lang.T("Λείπει το αρχείο ", "Missing file: ") & Path.Combine("tools", "exiftool", "exiftool.exe") & Lang.T(". Αποσυμπίεσε ξανά όλο τον φάκελο του MetaPin.", ". Unzip the whole MetaPin folder again."))
        End If
        Dim si As New ProcessStartInfo(cmd(0)) With {.UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardInput = True, .RedirectStandardOutput = True,
            .RedirectStandardError = True, .StandardInputEncoding = New UTF8Encoding(False), .StandardErrorEncoding = New UTF8Encoding(False)}
        For Each a In cmd.Skip(1) : si.ArgumentList.Add(a) : Next
        ' no settings file of another ExifTool on this PC may change what MetaPin does
        For Each a In {"-config", "", "-stay_open", "True", "-@", "-"} : si.ArgumentList.Add(a) : Next
        ' folders of a separate Perl installation must not be mixed in
        For Each v In {"PERL5LIB", "PERLLIB", "PERL5OPT", "EXIFTOOL_HOME"} : si.Environment.Remove(v) : Next
        _proc = Process.Start(si)
        Dim p = _proc
        AddHandler p.ErrorDataReceived, Sub(s, e)
                                            SyncLock _err
                                                If e.Data Is Nothing Then
                                                    _errDone?.TrySetResult()
                                                ElseIf _errMark IsNot Nothing AndAlso e.Data.Contains(_errMark) Then
                                                    _errDone?.TrySetResult()
                                                Else
                                                    _err.AppendLine(e.Data)
                                                End If
                                            End SyncLock
                                        End Sub
        p.BeginErrorReadLine()
    End Sub

    ''' <summary>A value or name as one line of the argument file.</summary>
    Public Shared Function Line(arg As String) As String
        arg = arg.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf)
        If Not arg.Contains(vbLf) Then Return arg
        Return "#[CSTR]" & arg.Replace("\", "\\").Replace(vbLf, "\n").Replace("""", "\""").Replace("$", "\$").Replace("@", "\@")
    End Function

    Public Async Function RunAsync(args As IEnumerable(Of String), Optional ct As CancellationToken = Nothing) As Task(Of Reply)
        Await _gate.WaitAsync(ct).ConfigureAwait(False)
        Try
            If _disposed Then Throw New ObjectDisposedException(NameOf(ExifTool))
            If _proc Is Nothing OrElse _proc.HasExited Then Start()
            _number += 1
            Dim mark = "{ready" & _number & "}"
            SyncLock _err
                _err.Clear()
                _errMark = "{done" & _number & "}"
                _errDone = New TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)
            End SyncLock
            Dim sb As New StringBuilder
            For Each a In {"-charset", "filename=UTF8", "-api", "QuickTimeUTC=1", "-api", "LargeFileSupport=1"}.Concat(args)
                sb.Append(Line(a)).Append(vbLf)
            Next
            sb.Append("-echo4").Append(vbLf).Append(_errMark).Append(vbLf).Append("-execute").Append(_number).Append(vbLf)
            Await _proc.StandardInput.WriteAsync(sb.ToString()).ConfigureAwait(False)
            Await _proc.StandardInput.FlushAsync().ConfigureAwait(False)
            Dim output = Await ReadUntilAsync(_proc.StandardOutput.BaseStream, Encoding.ASCII.GetBytes(mark)).ConfigureAwait(False)
            Await Task.WhenAny(_errDone.Task, Task.Delay(3000)).ConfigureAwait(False)
            Dim e As String
            SyncLock _err
                e = _err.ToString().Trim()
            End SyncLock
            Return New Reply With {.Out = output, .Err = e}
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is InvalidOperationException
            Kill()
            Throw New ExifToolException(ex.Message)
        Finally
            _gate.Release()
        End Try
    End Function

    Private Shared Async Function ReadUntilAsync(s As Stream, mark As Byte()) As Task(Of Byte())
        Dim ms As New MemoryStream, buf(65535) As Byte
        Do
            Dim n = Await s.ReadAsync(buf.AsMemory()).ConfigureAwait(False)
            If n = 0 Then Throw New IOException(Lang.T("Το ExifTool σταμάτησε απρόσμενα.", "ExifTool stopped unexpectedly."))
            ms.Write(buf, 0, n)
            ' the mark is the last thing, followed by a line end
            Dim len = CInt(ms.Length), tail = Math.Min(len, mark.Length + 2)
            Dim i = ms.GetBuffer().AsSpan(len - tail, tail).IndexOf(mark)
            If i >= 0 AndAlso ms.GetBuffer()(len - 1) = 10 Then
                ms.SetLength(len - tail + i)
                Return ms.ToArray()
            End If
        Loop
    End Function

    ''' <summary>Runs a command that prints JSON and returns the objects.</summary>
    Public Async Function JsonAsync(args As IEnumerable(Of String), Optional ct As CancellationToken = Nothing) As Task(Of List(Of Dictionary(Of String, String)))
        Dim r = Await RunAsync(args, ct).ConfigureAwait(False)
        Dim list As New List(Of Dictionary(Of String, String))
        Dim t = r.Text().Trim()
        If t = "" Then Return list
        Using doc = JsonDocument.Parse(t)
            For Each o In doc.RootElement.EnumerateArray()
                Dim d As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
                For Each p In o.EnumerateObject()
                    d.TryAdd(p.Name, AsText(p.Value))
                Next
                list.Add(d)
            Next
        End Using
        Return list
    End Function

    Private Shared Function AsText(v As JsonElement) As String
        Select Case v.ValueKind
            Case JsonValueKind.String : Return v.GetString()
            Case JsonValueKind.Array : Return String.Join("; ", v.EnumerateArray().Select(Function(x) AsText(x)))
            Case Else : Return v.GetRawText()
        End Select
    End Function

    Private Sub Kill()
        Try
            _proc?.Kill(True)
        Catch
        End Try
        _proc?.Dispose()
        _proc = Nothing
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        _disposed = True
        Try
            If _proc IsNot Nothing AndAlso Not _proc.HasExited Then
                If _gate.Wait(0) Then
                    _proc.StandardInput.Write("-stay_open" & vbLf & "False" & vbLf)
                    _proc.StandardInput.Flush()
                    _proc.WaitForExit(800)
                End If
            End If
        Catch
        End Try
        Kill()
    End Sub
End Class
