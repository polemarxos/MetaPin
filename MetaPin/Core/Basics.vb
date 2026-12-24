Imports System.IO
Imports System.Text.Json

''' <summary>Folders. Everything lives next to MetaPin.exe, so the whole folder can be moved to another disk or PC.</summary>
Public Module Paths
    Private _base As String

    Public Property BaseDir As String
        Get
            If _base Is Nothing Then _base = FindBase()
            Return _base
        End Get
        Set(value As String)
            _base = value
        End Set
    End Property

    ''' <summary>The folder of MetaPin.exe (the tools are always there, even when it can't be written).</summary>
    Public Property ExeDir As String = Path.GetDirectoryName(Environment.ProcessPath)

    Private Function FindBase() As String
        Try
            Dim probe = Path.Combine(ExeDir, ".metapin-" & Guid.NewGuid().ToString("N") & ".tmp")
            File.WriteAllText(probe, "")
            File.Delete(probe)
            Return ExeDir
        Catch
            Dim d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MetaPin")
            Directory.CreateDirectory(d)
            Return d
        End Try
    End Function

    Private Function Folder(name As String) As String
        Dim d = Path.Combine(BaseDir, name)
        Directory.CreateDirectory(d)
        Return d
    End Function

    Public ReadOnly Property Backups As String
        Get
            Return Folder("backups")
        End Get
    End Property

    Public ReadOnly Property TileCache As String
        Get
            Return Folder("map-cache")
        End Get
    End Property

    Public ReadOnly Property ExifTool As String
        Get
            Return Path.Combine(ExeDir, "tools", "exiftool", "exiftool.exe")
        End Get
    End Property
End Module

''' <summary>metapin.log next to the exe. Logging never throws.</summary>
Public Module Log
    Private ReadOnly _gate As New Object

    Public ReadOnly Property FilePath As String
        Get
            Return Path.Combine(Paths.BaseDir, "metapin.log")
        End Get
    End Property

    Public Sub Write(text As String, Optional ex As Exception = Nothing)
        Try
            SyncLock _gate
                Dim f = FilePath
                If File.Exists(f) AndAlso New FileInfo(f).Length > 1024 * 1024 Then File.Move(f, f & ".old", True)
                Dim line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Globalization.CultureInfo.InvariantCulture) & "  " & text
                If ex IsNot Nothing Then line &= Environment.NewLine & "    " & ex.ToString().Replace(vbLf, vbLf & "    ")
                File.AppendAllText(f, line & Environment.NewLine)
            End SyncLock
        Catch
        End Try
    End Sub
End Module

''' <summary>User interface language: every text is written as T("Greek", "English").</summary>
Public NotInheritable Class Lang
    Public Shared Property Greek As Boolean = True

    Public Shared Function T(el As String, en As String) As String
        Return If(Greek, el, en)
    End Function

    Public Shared ReadOnly Property Culture As Globalization.CultureInfo
        Get
            Return Globalization.CultureInfo.GetCultureInfo(If(Greek, "el-GR", "en-GB"))
        End Get
    End Property

    ''' <summary>"1 file" / "3 files".</summary>
    Public Shared Function Files(n As Integer) As String
        Return n.ToString(Culture) & " " & If(n = 1, T("αρχείο", "file"), T("αρχεία", "files"))
    End Function
End Class

Public Class AppSettings
    Public Property Language As String = ""            ' "", "el", "en"
    Public Property Theme As String = ""               ' "", "dark", "light"
    Public Property SaveAsCopy As Boolean = False
    Public Property Backups As Boolean = True
    Public Property BackupMaxMb As Integer = 500       ' 0 = no limit
    Public Property BackupDays As Integer = 30         ' 0 = keep for ever
    Public Property MapStyle As String = "street"
    Public Property MapLat As Double = 38.2
    Public Property MapLon As Double = 23.9
    Public Property MapZoom As Double = 6
    Public Property AutoAltitude As Boolean = True
    Public Property CheckUpdates As Boolean = True
    Public Property GpxGapMinutes As Integer = 10
    Public Property CameraOffsetMinutes As Integer? = Nothing
    Public Property WindowW As Integer = 0
    Public Property WindowH As Integer = 0
    Public Property Maximized As Boolean = False
    Public Property ListWidth As Integer = 0
    Public Property LastFolder As String = ""

    Private Shared Function FileName() As String
        Return Path.Combine(Paths.BaseDir, "settings.json")
    End Function

    Public Shared Function Load() As AppSettings
        Dim s As AppSettings = Nothing
        Try
            If File.Exists(FileName()) Then s = JsonSerializer.Deserialize(Of AppSettings)(File.ReadAllText(FileName()))
        Catch ex As Exception
            Log.Write("Could not read the settings", ex)
        End Try
        If s Is Nothing Then s = New AppSettings
        If Not (Math.Abs(s.MapLat) <= 85) Then s.MapLat = 38.2
        If Not (Math.Abs(s.MapLon) <= 180) Then s.MapLon = 23.9
        s.MapZoom = Math.Clamp(If(Double.IsNaN(s.MapZoom), 6, s.MapZoom), 2, 19)
        s.BackupMaxMb = Math.Max(0, s.BackupMaxMb)
        s.BackupDays = Math.Max(0, s.BackupDays)
        s.GpxGapMinutes = Math.Clamp(s.GpxGapMinutes, 1, 1440)
        Return s
    End Function

    Public Sub Save()
        Try
            Dim f = FileName()
            File.WriteAllText(f & ".tmp", JsonSerializer.Serialize(Me, New JsonSerializerOptions With {.WriteIndented = True}))
            File.Move(f & ".tmp", f, True)
        Catch ex As Exception
            Log.Write("Could not save the settings", ex)
        End Try
    End Sub
End Class
