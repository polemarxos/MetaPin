Imports System.Globalization
Imports System.IO
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks

Public Class TagRow
    Public Property Group As String
    Public Property Name As String
    Public Property Value As String
End Class

''' <summary>Reads what the app shows about files.</summary>
Public Class MetaReader
    Private ReadOnly _tool As ExifTool
    Private Shared ReadOnly Inv As CultureInfo = CultureInfo.InvariantCulture

    Public Sub New(tool As ExifTool)
        _tool = tool
    End Sub

    ''' <summary>In order of preference.</summary>
    Private Shared ReadOnly TextTags As New Dictionary(Of TextField, String()) From {
        {TextField.Author, {"IFD0:Artist", "XMP-dc:Creator", "IPTC:By-line", "ItemList:Artist", "ItemList:Author", "Keys:Artist", "Keys:Author", "UserData:Artist", "UserData:Author", "XMP-tiff:Artist"}},
        {TextField.Copyright, {"IFD0:Copyright", "XMP-dc:Rights", "IPTC:CopyrightNotice", "ItemList:Copyright", "Keys:Copyright", "UserData:Copyright"}},
        {TextField.Title, {"XMP-dc:Title", "IPTC:ObjectName", "IFD0:XPTitle", "ItemList:Title", "Keys:Title", "Keys:DisplayName", "UserData:Title"}},
        {TextField.Description, {"IFD0:ImageDescription", "XMP-dc:Description", "IPTC:Caption-Abstract", "ItemList:Description", "Keys:Description", "UserData:Description"}},
        {TextField.Make, {"IFD0:Make", "Keys:Make", "UserData:Make", "ItemList:Make", "XMP-tiff:Make"}},
        {TextField.Model, {"IFD0:Model", "Keys:Model", "UserData:Model", "ItemList:Model", "XMP-tiff:Model"}}}

    Private Shared ReadOnly PhotoDates As String() = {"ExifIFD:DateTimeOriginal", "ExifIFD:CreateDate", "XMP-exif:DateTimeOriginal", "XMP-photoshop:DateCreated", "XMP-xmp:CreateDate", "PNG:CreationTime"}
    Private Shared ReadOnly VideoDates As String() = {"Keys:CreationDate", "QuickTime:CreateDate", "QuickTime:MediaCreateDate", "RIFF:DateTimeOriginal", "Matroska:DateTimeOriginal", "H264:DateTimeOriginal", "ASF:CreationDate"}
    Private Shared ReadOnly Offsets As String() = {"ExifIFD:OffsetTimeOriginal", "ExifIFD:OffsetTime", "ExifIFD:OffsetTimeDigitized"}

    Private Shared ReadOnly Wanted As String() =
        TextTags.Values.SelectMany(Function(x) x).Concat(PhotoDates).Concat(VideoDates).Concat(Offsets).Concat({
            "Composite:GPSLatitude", "Composite:GPSLongitude", "Composite:GPSAltitude", "Composite:GPSAltitudeRef", "GPS:GPSAltitudeRef", "XMP-exif:GPSAltitudeRef", "XMP-exif:GPSLatitude", "XMP-exif:GPSLongitude", "XMP-exif:GPSAltitude",
            "GPS:GPSImgDirection", "XMP-exif:GPSImgDirection", "Composite:ImageSize", "IFD0:Orientation", "Composite:Rotation", "Duration", "FileSize",
            "Composite:LensID", "ExifIFD:LensModel", "Composite:LensSpec", "ExifIFD:ExposureTime", "ExifIFD:FNumber", "ExifIFD:ISO", "ExifIFD:FocalLength"}).
        Select(Function(x) "-" & x).ToArray()

    ''' <summary>Fills in the given files. A file that can't be read gets a ReadError.</summary>
    Public Async Function ReadAsync(files As IReadOnlyList(Of MediaFile), Optional ct As CancellationToken = Nothing) As Task
        If files.Count = 0 Then Return
        ' one command for many files; names come back with forward slashes
        Dim result = Await _tool.JsonAsync({"-j", "-n", "-G1", "-q", "-m"}.Concat(Wanted).Concat({"-Error", "-MIMEType"}).Concat(files.Select(Function(f) f.FullPath)), ct).ConfigureAwait(False)
        Dim byName As New Dictionary(Of String, Dictionary(Of String, String))(StringComparer.Ordinal)
        For Each r In result
            Dim n As String = Nothing
            If r.TryGetValue("SourceFile", n) Then byName(n.Replace("\"c, "/"c)) = r
        Next
        For Each f In files
            Dim d As Dictionary(Of String, String) = Nothing
            If byName.TryGetValue(f.FullPath.Replace("\"c, "/"c), d) Then
                Fill(f, d)
            Else
                f.ReadError = Lang.T("Δεν διαβάζεται αυτό το αρχείο", "This file can't be read")
            End If
            f.Loaded = True
        Next
    End Function

    Private Shared Function First(d As Dictionary(Of String, String), ParamArray names As String()) As String
        For Each n In names
            Dim v As String = Nothing
            If d.TryGetValue(n, v) AndAlso Not String.IsNullOrWhiteSpace(v) Then Return v.Trim()
        Next
        Return ""
    End Function

    Private Shared Function Num(s As String) As Double?
        Dim v As Double
        Return If(Double.TryParse(s, NumberStyles.Float, Inv, v) AndAlso Not Double.IsNaN(v) AndAlso Not Double.IsInfinity(v), v, CType(Nothing, Double?))
    End Function

    Private Shared Sub Fill(f As MediaFile, d As Dictionary(Of String, String))
        f.ReadError = First(d, "ExifTool:Error", "Error")
        If f.ReadError = "" AndAlso Not Regex.IsMatch(First(d, "File:MIMEType"), "^(image|video)/|photoshop|vnd\.ms-asf|octet-stream|^$") Then f.ReadError = Lang.T("δεν είναι φωτογραφία ή βίντεο", "not a photo or video")
        If f.ReadError <> "" Then f.ReadError = Lang.T("Δεν διαβάζεται αυτό το αρχείο", "This file can't be read") & " (" & f.ReadError & ")"
        f.Point = PointOf(d)

        f.Taken = Nothing
        f.Offset = Nothing
        For Each n In If(f.IsVideo, VideoDates, PhotoDates)
            Dim o As TimeSpan? = Nothing
            Dim t = ParseDate(First(d, n), o)
            If t Is Nothing Then Continue For
            f.Taken = t
            f.Offset = o
            Exit For
        Next
        If Not f.IsVideo AndAlso f.Taken.HasValue AndAlso f.Offset Is Nothing Then f.Offset = ParseOffset(First(d, Offsets))

        f.Text.Clear()
        For Each kv In TextTags
            Dim v = First(d, kv.Value)
            If v <> "" Then f.Text(kv.Key) = v
        Next

        Dim m = Regex.Match(First(d, "Composite:ImageSize"), "^(\d+)\D+(\d+)$")
        f.Width = If(m.Success, Integer.Parse(m.Groups(1).Value), 0)
        f.Height = If(m.Success, Integer.Parse(m.Groups(2).Value), 0)
        Dim turn = First(d, "IFD0:Orientation")
        f.Rotation = CInt(If(turn <> "", If(turn = "6" OrElse turn = "5", 90, If(turn = "8" OrElse turn = "7", 270, If(turn = "3" OrElse turn = "4", 180, 0))), If(Num(First(d, "Composite:Rotation")), 0)))
        If f.IsVideo Then f.Seconds = If(Num(First(d, d.Keys.Where(Function(k) k.EndsWith(":Duration", StringComparison.OrdinalIgnoreCase)).ToArray())), 0)
        Try
            f.Size = New FileInfo(f.FullPath).Length
        Catch
        End Try

        f.Lens = First(d, "ExifIFD:LensModel", "Composite:LensID")
        If Num(f.Lens).HasValue OrElse Regex.IsMatch(f.Lens, "^[\d ]+$") Then f.Lens = ""
        Dim parts As New List(Of String)
        Dim e = Num(First(d, "ExifIFD:ExposureTime"))
        If e.HasValue AndAlso e.Value > 0 Then parts.Add(If(e.Value < 0.3, "1/" & Math.Round(1 / e.Value).ToString(Inv), e.Value.ToString("0.#", Lang.Culture)) & " s")
        Dim a = Num(First(d, "ExifIFD:FNumber"))
        If a.HasValue AndAlso a.Value > 0 Then parts.Add("f/" & a.Value.ToString("0.#", Inv))
        Dim iso = First(d, "ExifIFD:ISO")
        If iso <> "" Then parts.Add("ISO " & iso.Split(" "c, ";"c)(0))
        Dim fl = Num(First(d, "ExifIFD:FocalLength"))
        If fl.HasValue AndAlso fl.Value > 0 Then parts.Add(fl.Value.ToString("0.#", Lang.Culture) & " mm")
        f.Exposure = String.Join("  ·  ", parts)
    End Sub

    Public Shared Function PointOf(d As Dictionary(Of String, String)) As GeoPoint
        Dim lat = Num(First(d, "Composite:GPSLatitude")), lon = Num(First(d, "Composite:GPSLongitude")), alt = Num(First(d, "Composite:GPSAltitude"))
        If lat Is Nothing OrElse lon Is Nothing Then
            lat = Num(First(d, "XMP-exif:GPSLatitude")) : lon = Num(First(d, "XMP-exif:GPSLongitude")) : alt = Num(First(d, "XMP-exif:GPSAltitude"))
        End If
        ' below sea level: some files give a plain number and a separate "below" mark
        If alt.HasValue AndAlso alt.Value > 0 AndAlso First(d, "GPS:GPSAltitudeRef", "XMP-exif:GPSAltitudeRef", "Composite:GPSAltitudeRef") = "1" Then alt = -alt
        ' cameras without a fix write 0, 0
        If lat Is Nothing OrElse lon Is Nothing OrElse (lat.Value = 0 AndAlso lon.Value = 0) OrElse Not GeoPoint.Valid(lat.Value, lon.Value) Then Return Nothing
        Dim dir = Num(First(d, "GPS:GPSImgDirection", "XMP-exif:GPSImgDirection"))
        If dir.HasValue AndAlso (dir.Value < 0 OrElse dir.Value > 360) Then dir = Nothing
        Return New GeoPoint(lat.Value, lon.Value, alt, dir)
    End Function

    ''' <summary>"2026:12:24 10:20:30.12+02:00" and the ISO form that some files use.</summary>
    Public Shared Function ParseDate(s As String, ByRef offset As TimeSpan?) As DateTime?
        offset = Nothing
        Dim m = Regex.Match(If(s, ""), "^(\d{4})[:\-](\d\d)[:\-](\d\d)[ T](\d\d):(\d\d)(?::(\d\d))?(?:\.\d+)?\s*(Z|[+\-]\d\d:?\d\d)?")
        If Not m.Success Then Return Nothing
        Dim n = Function(i As Integer) If(m.Groups(i).Success, Integer.Parse(m.Groups(i).Value), 0)
        Try
            If n(1) < 1905 Then Return Nothing          ' an empty video date is 1904
            Dim d = New DateTime(n(1), n(2), n(3), n(4), n(5), Math.Min(59, n(6)))
            If m.Groups(7).Success Then offset = ParseOffset(m.Groups(7).Value)
            Return d
        Catch ex As ArgumentException
            Return Nothing
        End Try
    End Function

    Public Shared Function ParseOffset(s As String) As TimeSpan?
        If s = "Z" Then Return TimeSpan.Zero
        Dim m = Regex.Match(If(s, ""), "^([+\-])(\d\d):?(\d\d)$")
        If Not m.Success Then Return Nothing
        Dim o = New TimeSpan(Integer.Parse(m.Groups(2).Value), Integer.Parse(m.Groups(3).Value), 0)
        If o > TimeSpan.FromHours(14) Then Return Nothing
        Return If(m.Groups(1).Value = "-", -o, o)
    End Function

    ''' <summary>Every tag, for the "All tags" window. Values as people read them.</summary>
    Public Async Function AllTagsAsync(file As String) As Task(Of List(Of TagRow))
        Dim r = Await _tool.JsonAsync({"-j", "-G1", "-a", "-q", "-m", file}).ConfigureAwait(False)
        Dim rows As New List(Of TagRow)
        If r.Count = 0 Then Return rows
        For Each kv In r(0)
            Dim i = kv.Key.IndexOf(":"c)
            If i < 0 Then Continue For                  ' SourceFile
            rows.Add(New TagRow With {.Group = kv.Key.Substring(0, i), .Name = kv.Key.Substring(i + 1), .Value = kv.Value})
        Next
        Return rows
    End Function

    ''' <summary>The names of all tags in the file, with raw values.</summary>
    Public Async Function RawAsync(file As String, Optional embedded As Boolean = False) As Task(Of Dictionary(Of String, String))
        Dim args As New List(Of String) From {"-j", "-n", "-G1", "-a", "-q", "-m"}
        If embedded Then args.Add("-ee")
        args.Add(file)
        Dim r = Await _tool.JsonAsync(args).ConfigureAwait(False)
        Return If(r.Count > 0, r(0), New Dictionary(Of String, String))
    End Function

    ''' <summary>The small picture stored inside a photo (RAW, HEIC …), or Nothing.</summary>
    Public Async Function PreviewAsync(file As String) As Task(Of Byte())
        For Each t In {"-PreviewImage", "-JpgFromRaw", "-ThumbnailImage", "-OtherImage", "-CoverArt"}
            Dim r = Await _tool.RunAsync({"-b", "-q", "-m", t, file}).ConfigureAwait(False)
            If r.Out.Length > 500 Then Return r.Out
        Next
        Return Nothing
    End Function
End Class
