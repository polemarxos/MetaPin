Imports System.IO

''' <summary>A place on Earth. Altitude in metres above sea level, direction in degrees (0 = north, clockwise).</summary>
Public Class GeoPoint
    Public ReadOnly Property Lat As Double
    Public ReadOnly Property Lon As Double
    Public ReadOnly Property Alt As Double?
    Public ReadOnly Property Direction As Double?

    Public Sub New(lat As Double, lon As Double, Optional alt As Double? = Nothing, Optional direction As Double? = Nothing)
        If Not Valid(lat, lon) Then Throw New ArgumentOutOfRangeException(NameOf(lat), "Coordinates out of range")
        Me.Lat = lat
        Me.Lon = lon
        Me.Alt = alt
        Me.Direction = direction
    End Sub

    Public Shared Function Valid(lat As Double, lon As Double) As Boolean
        Return lat >= -90 AndAlso lat <= 90 AndAlso lon >= -180 AndAlso lon <= 180
    End Function

    Public Function SamePlace(o As GeoPoint) As Boolean
        Return o IsNot Nothing AndAlso Math.Abs(o.Lat - Lat) < 0.0000006 AndAlso Math.Abs(o.Lon - Lon) < 0.0000006
    End Function

    Public Function WithExtra(alt As Double?, direction As Double?) As GeoPoint
        Return New GeoPoint(Lat, Lon, alt, direction)
    End Function
End Class

Public Enum TextField
    Author
    Copyright
    Title
    Description
    Make
    Model
End Enum

Public Enum GpsAction
    Keep
    Remove
    SetPoint
End Enum

Public Enum DateAction
    Keep
    SetTime
    Shift
End Enum

''' <summary>Everything one save can change.</summary>
Public Class MetaEdit
    Public Property Gps As GpsAction = GpsAction.Keep
    Public Property Point As GeoPoint
    ''' <summary>An empty altitude or direction in Point removes the old one, unless it is kept.</summary>
    Public Property KeepAltitude As Boolean
    Public Property KeepDirection As Boolean
    Public Property DateMode As DateAction = DateAction.Keep
    Public Property Time As DateTime
    ''' <summary>Time zone of Time; empty = the file's own, or this PC's.</summary>
    Public Property Offset As TimeSpan?
    Public Property ShiftSeconds As Long
    ''' <summary>Field → new value; an empty text clears the field.</summary>
    Public Property Text As New Dictionary(Of TextField, String)
    ''' <summary>Any other tag, "Group1:Tag" → value; Nothing deletes it.</summary>
    Public Property Raw As New Dictionary(Of String, String)
    Public Property StripAll As Boolean

    Public Shared Function Location(p As GeoPoint) As MetaEdit
        Return New MetaEdit With {.Gps = GpsAction.SetPoint, .Point = p}
    End Function

    Public Shared Function NoLocation() As MetaEdit
        Return New MetaEdit With {.Gps = GpsAction.Remove}
    End Function

    Public ReadOnly Property IsEmpty As Boolean
        Get
            Return Gps = GpsAction.Keep AndAlso DateMode = DateAction.Keep AndAlso Text.Count = 0 AndAlso Raw.Count = 0 AndAlso Not StripAll
        End Get
    End Property

    ''' <summary>Short name kept in the history.</summary>
    Public Function ActionName() As String
        If StripAll Then Return "STRIP"
        If Gps = GpsAction.Remove Then Return "NOGPS"
        If Gps = GpsAction.SetPoint Then Return "GPS"
        If DateMode <> DateAction.Keep Then Return "DATE"
        If Text.Count > 0 Then Return "TEXT"
        Return "TAG"
    End Function

    Public Function Detail() As String
        If StripAll Then Return ""
        If Gps = GpsAction.SetPoint Then Return Coords.Format(Point)
        If DateMode = DateAction.SetTime Then Return Time.ToString("yyyy-MM-dd HH:mm:ss", Globalization.CultureInfo.InvariantCulture)
        If DateMode = DateAction.Shift Then Return Fmt.Shift(ShiftSeconds)
        If Raw.Count > 0 Then Return String.Join(", ", Raw.Keys)
        If Text.Count > 0 Then Return String.Join(", ", Text.Values.Where(Function(v) v <> ""))
        Return ""
    End Function
End Class

Public Enum MediaKind
    Image
    Video
End Enum

Public Class MediaFormat
    Public ReadOnly Property Name As String
    Public ReadOnly Property Kind As MediaKind
    Public ReadOnly Property Writable As Boolean
    ''' <summary>Camera RAW: its private data is needed to open the picture, so "remove all" is not offered.</summary>
    Public ReadOnly Property IsRaw As Boolean
    ''' <summary>Formats that can only hold XMP, not EXIF.</summary>
    Public ReadOnly Property XmpOnly As Boolean

    Private Sub New(name As String, kind As MediaKind, writable As Boolean, Optional raw As Boolean = False, Optional xmpOnly As Boolean = False)
        Me.Name = name
        Me.Kind = kind
        Me.Writable = writable
        IsRaw = raw
        Me.XmpOnly = xmpOnly
    End Sub

    Private Shared ReadOnly All As New Dictionary(Of String, MediaFormat)(StringComparer.OrdinalIgnoreCase)

    Shared Sub New()
        Dim add = Sub(f As MediaFormat, exts As String)
                      For Each e In exts.Split(" "c) : All("." & e) = f : Next
                  End Sub
        add(New MediaFormat("JPEG", MediaKind.Image, True), "jpg jpeg jpe jfif")
        add(New MediaFormat("PNG", MediaKind.Image, True), "png")
        add(New MediaFormat("WebP", MediaKind.Image, True), "webp")
        add(New MediaFormat("HEIC", MediaKind.Image, True), "heic heif hif")
        add(New MediaFormat("AVIF", MediaKind.Image, True), "avif")
        add(New MediaFormat("TIFF", MediaKind.Image, True), "tif tiff")
        add(New MediaFormat("JPEG XL", MediaKind.Image, False), "jxl")
        add(New MediaFormat("PSD", MediaKind.Image, True), "psd")
        add(New MediaFormat("GIF", MediaKind.Image, True, False, True), "gif")
        add(New MediaFormat("DNG", MediaKind.Image, True, True), "dng")
        For Each e In "cr2 cr3 nef nrw arw srw orf rw2 raf pef 3fr fff iiq mos mef mrw rwl erf".Split(" "c)
            add(New MediaFormat(e.ToUpperInvariant(), MediaKind.Image, True, True), e)
        Next
        For Each e In "crw bmp ico srf sr2 x3f kdc dcr".Split(" "c)
            add(New MediaFormat(e.ToUpperInvariant(), MediaKind.Image, False), e)
        Next
        add(New MediaFormat("MP4", MediaKind.Video, True), "mp4 m4v")
        add(New MediaFormat("MOV", MediaKind.Video, True), "mov qt")
        add(New MediaFormat("3GP", MediaKind.Video, True), "3gp 3g2")
        For Each e In "mkv webm avi wmv mts m2ts mpg mpeg flv vob ts".Split(" "c)
            add(New MediaFormat(e.ToUpperInvariant(), MediaKind.Video, False), e)
        Next
    End Sub

    ''' <summary>The format of a file by its name, or Nothing when MetaPin doesn't open it.</summary>
    Public Shared Function ForFile(file As String) As MediaFormat
        Dim f As MediaFormat = Nothing
        Return If(All.TryGetValue(Path.GetExtension(file), f), f, Nothing)
    End Function

    Public Shared Function DialogFilter() As String
        Dim list = Function(k As MediaKind) String.Join(";", All.Where(Function(x) x.Value.Kind = k).Select(Function(x) "*" & x.Key))
        Return Lang.T("Φωτογραφίες και βίντεο", "Photos and videos") & "|" & list(MediaKind.Image) & ";" & list(MediaKind.Video) & "|" &
               Lang.T("Φωτογραφίες", "Photos") & "|" & list(MediaKind.Image) & "|" & Lang.T("Βίντεο", "Videos") & "|" & list(MediaKind.Video)
    End Function
End Class

''' <summary>One opened file and what is known about it.</summary>
Public Class MediaFile
    Public ReadOnly Property FullPath As String
    Public ReadOnly Property Format As MediaFormat
    Public Property Loaded As Boolean
    Public Property ReadError As String = ""
    Public Property Point As GeoPoint
    Public Property Taken As DateTime?
    Public Property Offset As TimeSpan?
    Public Property Text As New Dictionary(Of TextField, String)
    Public Property Width As Integer
    Public Property Height As Integer
    Public Property Seconds As Double
    Public Property Rotation As Integer
    Public Property Size As Long
    Public Property Lens As String = ""
    Public Property Exposure As String = ""

    Public Sub New(path As String, format As MediaFormat)
        FullPath = path
        Me.Format = format
    End Sub

    Public ReadOnly Property Name As String
        Get
            Return Path.GetFileName(FullPath)
        End Get
    End Property

    Public ReadOnly Property IsVideo As Boolean
        Get
            Return Format.Kind = MediaKind.Video
        End Get
    End Property

    Public Function GetText(f As TextField) As String
        Dim v As String = Nothing
        Return If(Text.TryGetValue(f, v), v, "")
    End Function
End Class

''' <summary>Texts for sizes, times and lengths.</summary>
Public NotInheritable Class Fmt
    Public Shared Function Size(n As Long) As String
        If n < 1024 Then Return n & " B"
        Dim v = n / 1024.0, u = 0
        Dim units = {"KB", "MB", "GB", "TB"}
        Do While v >= 1024 AndAlso u < units.Length - 1
            v /= 1024 : u += 1
        Loop
        Return v.ToString(If(v >= 100, "0", "0.#"), Lang.Culture) & " " & units(u)
    End Function

    Public Shared Function Shift(seconds As Long) As String
        Dim s = Math.Abs(seconds)
        Dim t = $"{s \ 3600 Mod 24:00}:{s \ 60 Mod 60:00}:{s Mod 60:00}"
        If s >= 86400 Then t = (s \ 86400) & Lang.T(" ημ. ", " d ") & t
        Return If(seconds < 0, "−", "+") & t
    End Function

    Public Shared Function Offset(o As TimeSpan) As String
        Return "UTC" & If(o < TimeSpan.Zero, "−", "+") & o.Duration().ToString("hh\:mm")
    End Function

    Public Shared Function DateTime(d As DateTime) As String
        Return d.ToString("d MMM yyyy, HH:mm:ss", Lang.Culture)
    End Function

    Public Shared Function Duration(seconds As Double) As String
        Dim t = TimeSpan.FromSeconds(Math.Round(seconds))
        Return If(t.TotalHours >= 1, CInt(Math.Floor(t.TotalHours)) & t.ToString("\:mm\:ss"), t.ToString("m\:ss"))
    End Function
End Class
