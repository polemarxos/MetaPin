Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading.Tasks

Public Enum WriteOutcome
    Changed
    Same
End Enum

''' <summary>Turns an edit into ExifTool arguments and writes the result into a new file. The original is only read.</summary>
Public Class MetaWriter
    Private ReadOnly _tool As ExifTool
    Private ReadOnly _reader As MetaReader
    Private Shared ReadOnly Inv As CultureInfo = CultureInfo.InvariantCulture

    Public Sub New(tool As ExifTool)
        _tool = tool
        _reader = New MetaReader(tool)
    End Sub

    ''' <summary>Address fields that describe the old place.</summary>
    Private Shared ReadOnly PlaceTags As String() = {
        "XMP-photoshop:City", "XMP-photoshop:State", "XMP-photoshop:Country", "XMP-iptcCore:Location", "XMP-iptcCore:CountryCode",
        "XMP-iptcExt:LocationShown", "XMP-iptcExt:LocationCreated", "IPTC:City", "IPTC:Sub-location", "IPTC:Province-State",
        "IPTC:Country-PrimaryLocationCode", "IPTC:Country-PrimaryLocationName", "GPS:GPSAreaInformation", "GPS:GPSHPositioningError"}

    ''' <summary>Creates output from source with the edit applied. Throws when it can't be done; then there is no output.</summary>
    Public Async Function WriteAsync(source As String, format As MediaFormat, edit As MetaEdit, output As String) As Task(Of WriteOutcome)
        If Not format.Writable Then Throw New NotSupportedException(Lang.T($"Τα αρχεία {format.Name} διαβάζονται, αλλά δεν αλλάζουν", $"{format.Name} files can be read but not changed"))
        If edit.StripAll AndAlso format.IsRaw Then Throw New NotSupportedException(Lang.T("Τα αρχεία RAW χρειάζονται τα μεταδεδομένα τους για να ανοίξουν", "RAW files need their metadata to open"))
        Dim have = Await _reader.RawAsync(source).ConfigureAwait(False)
        Dim args = Arguments(have, format, edit)
        If args.Count = 0 Then Return WriteOutcome.Same

        Dim all As New List(Of String) From {"-m"}
        all.AddRange(args)
        Dim beside = Path.GetDirectoryName(source).Equals(Path.GetDirectoryName(output), StringComparison.Ordinal)
        Try
            If beside Then
                ' "%d" is the folder of the source: a folder name with a real "%" can't be written out here
                all.AddRange({"-o", "%d" & Path.GetFileName(output), source})
            Else
                File.Copy(source, output)
                all.AddRange({"-overwrite_original", output})
            End If
            Dim r = Await _tool.RunAsync(all).ConfigureAwait(False)
            Dim said = r.Text()
            If Not File.Exists(output) OrElse New FileInfo(output).Length = 0 OrElse r.Err.Contains("Error:", StringComparison.OrdinalIgnoreCase) Then
                Throw New ExifToolException(Reason(r.Err, said))
            End If
            Dim changed = Regex.IsMatch(said, "\b[1-9]\d* image files (created|updated)")
            If edit.Raw.Count > 0 AndAlso Not changed Then
                Throw New ExifToolException(If(r.Err <> "", Reason(r.Err, said), Lang.T("Αυτό το πεδίο δεν αλλάζει", "This tag can't be changed")))
            End If
            If edit.Gps <> GpsAction.Keep AndAlso format.Kind = MediaKind.Image Then
                If MotionPhoto.Patch(output, If(edit.Gps = GpsAction.SetPoint, edit.Point, Nothing)) Then changed = True
            End If
            Await CheckAsync(output, edit).ConfigureAwait(False)
            If Not changed Then
                File.Delete(output)
                Return WriteOutcome.Same
            End If
            Return WriteOutcome.Changed
        Catch
            Try
                File.Delete(output)
            Catch
            End Try
            Throw
        End Try
    End Function

    ''' <summary>Reads the new file back before it replaces the original.</summary>
    Private Async Function CheckAsync(file As String, edit As MetaEdit) As Task
        If edit.Gps = GpsAction.Keep AndAlso Not edit.StripAll Then Return
        Dim now = Await _reader.RawAsync(file).ConfigureAwait(False)
        Dim p = MetaReader.PointOf(now)
        If edit.Gps = GpsAction.SetPoint Then
            If p Is Nothing OrElse Math.Abs(p.Lat - edit.Point.Lat) > 0.00002 OrElse Math.Abs(p.Lon - edit.Point.Lon) > 0.00002 Then
                Throw New ExifToolException(Lang.T("Η τοποθεσία δεν γράφτηκε σωστά και το αρχείο έμεινε όπως ήταν", "The location wasn't written correctly, so the file was left as it was"))
            End If
        ElseIf p IsNot Nothing Then
            Throw New ExifToolException(Lang.T("Η τοποθεσία δεν αφαιρείται από αυτό το αρχείο", "The location can't be removed from this file"))
        End If
    End Function

    Private Shared Function Reason(err As String, said As String) As String
        Dim first = err.Split({vbLf, vbCr}, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(Function(l) l.Contains("Error", StringComparison.OrdinalIgnoreCase))
        If first Is Nothing Then first = err.Split({vbLf, vbCr}, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
        If String.IsNullOrWhiteSpace(first) Then first = said.Trim()
        first = Regex.Replace(first, "^\s*(Error|Warning):\s*", "", RegexOptions.IgnoreCase)
        first = Regex.Replace(first, "\s+-\s+\S*[/\\].*$", "")      ' the file name at the end
        Return If(first = "", Lang.T("Άγνωστο σφάλμα", "Unknown error"), first)
    End Function

    ''' <summary>Is there still location data in the file that MetaPin can't take out (a GPS track inside a video, maker notes)?</summary>
    Public Async Function LeftoverLocationAsync(file As String) As Task(Of Boolean)
        Dim d = Await _reader.RawAsync(file, True).ConfigureAwait(False)
        Return d.Any(Function(kv) Regex.IsMatch(kv.Key, ":(GPS(Latitude|Longitude|Position|Coordinates)|LocationInformation|City|Landmark|Sub-location)$", RegexOptions.IgnoreCase) AndAlso
                         kv.Value.Trim() <> "" AndAlso Not Regex.IsMatch(kv.Value, "^[0 .,;]*$") AndAlso Not Regex.IsMatch(kv.Value, "^(n/a|unknown|none|---)$", RegexOptions.IgnoreCase))
    End Function

    ' ---------- arguments ----------

    Private Shared Function N(v As Double, Optional digits As Integer = 8) As String
        Return Math.Round(v, digits).ToString("0." & New String("#"c, digits), Inv)
    End Function

    Public Shared Function Arguments(have As Dictionary(Of String, String), format As MediaFormat, edit As MetaEdit) As List(Of String)
        Dim a As New List(Of String)
        Dim has = Function(t As String) have.ContainsKey(t)
        If edit.StripAll Then
            a.Add("-all=")
            If format.Kind = MediaKind.Image Then
                a.AddRange({"--ICC_Profile:all", "-CommonIFD0=", "-tagsfromfile", "@", "-IFD0:Orientation", "-ColorSpaceTags"})
            End If
            Return a
        End If
        Select Case edit.Gps
            Case GpsAction.SetPoint : SetGps(a, have, format, edit)
            Case GpsAction.Remove
                If format.Kind = MediaKind.Video Then
                    a.AddRange({"-QuickTime:GPSCoordinates=", "-Keys:GPSCoordinates=", "-ItemList:GPSCoordinates=", "-UserData:GPSCoordinates=", "-UserData:LocationInformation="})
                    a.AddRange(have.Keys.Where(Function(k) Regex.IsMatch(k, "^(Keys|UserData|ItemList):(Location|GPS)", RegexOptions.IgnoreCase)).Select(Function(k) $"-{k}="))
                Else
                    a.Add("-GPS:all=")
                End If
                a.AddRange(have.Keys.Where(Function(k) Regex.IsMatch(k, "^(XMP-[\w\-]+:(\w*GPS\w*|(Absolute|Relative)Altitude)|XMP-(iptcExt|iptcCore):\w*(Location|Country)\w*|[\w\-]+:(City|Landmark|State|Country))$", RegexOptions.IgnoreCase) AndAlso Not k.StartsWith("Composite")).Select(Function(k) $"-{k}="))
                a.AddRange(PlaceTags.Select(Function(t) $"-{t}="))
        End Select
        If edit.DateMode = DateAction.SetTime Then SetDate(a, has, have, format, edit)
        If edit.DateMode = DateAction.Shift AndAlso edit.ShiftSeconds <> 0 Then ShiftDate(a, have, format, edit.ShiftSeconds)
        For Each kv In edit.Text : SetText(a, has, format, kv.Key, kv.Value.Trim()) : Next
        For Each kv In edit.Raw : a.Add($"-{kv.Key}={kv.Value}") : Next
        Return a
    End Function

    Private Shared Sub SetGps(a As List(Of String), have As Dictionary(Of String, String), format As MediaFormat, edit As MetaEdit)
        Dim has = Function(t As String) have.ContainsKey(t)
        Dim p = edit.Point, old = MetaReader.PointOf(have)
        If old IsNot Nothing Then p = p.WithExtra(If(edit.KeepAltitude, If(p.Alt, old.Alt), p.Alt), If(edit.KeepDirection, If(p.Direction, old.Direction), p.Direction))
        Dim lat = N(p.Lat), lon = N(p.Lon)
        If format.Kind = MediaKind.Video Then
            Dim v = lat & ", " & lon & If(p.Alt.HasValue, ", " & N(p.Alt.Value, 3), "")
            ' Apple reads Keys, Android and Google Photos read UserData
            a.Add("-Keys:GPSCoordinates=" & v)
            a.Add("-UserData:GPSCoordinates=" & v)
            If has("ItemList:GPSCoordinates") Then a.Add("-ItemList:GPSCoordinates=" & v)
            ' the 3GPP place and Apple's place names belong to the old spot
            a.Add("-UserData:LocationInformation=")
            For Each t In {"LocationName", "LocationBody", "LocationNote", "LocationRole", "LocationDate", "LocationAccuracyHorizontal"}
                If has("Keys:" & t) Then a.Add($"-Keys:{t}=")
            Next
        ElseIf Not format.XmpOnly Then
            a.Add("-GPS:GPSLatitude=" & N(Math.Abs(p.Lat)))
            a.Add("-GPS:GPSLatitudeRef=" & If(p.Lat >= 0, "N", "S"))
            a.Add("-GPS:GPSLongitude=" & N(Math.Abs(p.Lon)))
            a.Add("-GPS:GPSLongitudeRef=" & If(p.Lon >= 0, "E", "W"))
            a.Add("-GPS:GPSMapDatum=WGS-84")
            a.Add("-GPS:GPSAltitude=" & If(p.Alt.HasValue, N(Math.Abs(p.Alt.Value), 3), ""))
            a.Add("-GPS:GPSAltitudeRef#=" & If(p.Alt.HasValue, If(p.Alt.Value < 0, "1", "0"), ""))
            a.Add("-GPS:GPSImgDirection=" & If(p.Direction.HasValue, N(p.Direction.Value, 2), ""))
            a.Add("-GPS:GPSImgDirectionRef=" & If(p.Direction.HasValue, "T", ""))
        End If
        ' XMP is kept in step: always for formats without EXIF, otherwise only where it is already used
        If format.XmpOnly OrElse has("XMP-exif:GPSLatitude") OrElse has("XMP-exif:GPSLongitude") Then
            a.Add("-XMP-exif:GPSLatitude=" & lat)
            a.Add("-XMP-exif:GPSLongitude=" & lon)
            a.Add("-XMP-exif:GPSAltitude=" & If(p.Alt.HasValue, N(Math.Abs(p.Alt.Value), 3), ""))
            a.Add("-XMP-exif:GPSAltitudeRef#=" & If(p.Alt.HasValue, If(p.Alt.Value < 0, "1", "0"), ""))
            a.Add("-XMP-exif:GPSImgDirection=" & If(p.Direction.HasValue, N(p.Direction.Value, 2), ""))
            a.Add("-XMP-exif:GPSImgDirectionRef=" & If(p.Direction.HasValue, "T", ""))
        End If
        If has("XMP-drone-dji:GPSLatitude") Then a.Add("-XMP-drone-dji:GPSLatitude=" & lat)
        For Each t In {"GPSLongitude", "GPSLongtitude"}
            If has("XMP-drone-dji:" & t) Then a.Add($"-XMP-drone-dji:{t}={lon}")
        Next
        If p.Alt.HasValue AndAlso has("XMP-drone-dji:AbsoluteAltitude") Then a.Add("-XMP-drone-dji:AbsoluteAltitude=" & p.Alt.Value.ToString("+0.00;-0.00", Inv))
        a.AddRange(PlaceTags.Select(Function(t) $"-{t}="))
    End Sub

    Private Shared ReadOnly VideoTimes As String() = {"CreateDate", "ModifyDate", "TrackCreateDate", "TrackModifyDate", "MediaCreateDate", "MediaModifyDate"}

    Private Shared Sub SetDate(a As List(Of String), has As Func(Of String, Boolean), have As Dictionary(Of String, String), format As MediaFormat, e As MetaEdit)
        Dim t = e.Time.ToString("yyyy:MM:dd HH:mm:ss", Inv)
        Dim zone = Function(o As TimeSpan) If(o < TimeSpan.Zero, "-", "+") & o.Duration().ToString("hh\:mm", Inv)
        If format.Kind = MediaKind.Video Then
            Dim o = e.Offset
            Dim old As String = Nothing
            If o Is Nothing AndAlso have.TryGetValue("Keys:CreationDate", old) Then MetaReader.ParseDate(old, o)
            If o Is Nothing Then o = TimeZoneInfo.Local.GetUtcOffset(e.Time)
            Dim full = t & zone(o.Value)
            For Each v In VideoTimes : a.Add($"-QuickTime:{v}={full}") : Next
            a.Add("-Keys:CreationDate=" & full)
            Return
        End If
        If Not format.XmpOnly Then
            For Each v In {"ExifIFD:DateTimeOriginal", "ExifIFD:CreateDate", "IFD0:ModifyDate"} : a.Add($"-{v}={t}") : Next
            For Each v In {"SubSecTime", "SubSecTimeOriginal", "SubSecTimeDigitized"} : a.Add($"-ExifIFD:{v}=") : Next
            If e.Offset.HasValue Then
                For Each v In {"OffsetTime", "OffsetTimeOriginal", "OffsetTimeDigitized"} : a.Add($"-ExifIFD:{v}={zone(e.Offset.Value)}") : Next
            End If
        End If
        Dim withZone = t & If(e.Offset.HasValue, zone(e.Offset.Value), "")
        For Each v In {"XMP-exif:DateTimeOriginal", "XMP-photoshop:DateCreated", "XMP-xmp:CreateDate", "XMP-xmp:ModifyDate", "XMP-exif:DateTimeDigitized"}
            If has(v) OrElse (format.XmpOnly AndAlso v = "XMP-exif:DateTimeOriginal") Then a.Add($"-{v}={withZone}")
        Next
        If has("IPTC:DateCreated") Then a.Add("-IPTC:DateCreated=" & e.Time.ToString("yyyy:MM:dd", Inv))
        If has("IPTC:TimeCreated") Then a.Add("-IPTC:TimeCreated=" & e.Time.ToString("HH:mm:ss", Inv) & If(e.Offset.HasValue, zone(e.Offset.Value), ""))
        If has("PNG:CreationTime") Then a.Add("-PNG:CreationTime=" & t)
    End Sub

    ''' <summary>Every date in the file moves by the same amount. New values are worked out here, one by one.</summary>
    Private Shared Sub ShiftDate(a As List(Of String), have As Dictionary(Of String, String), format As MediaFormat, seconds As Long)
        Dim tags = If(format.Kind = MediaKind.Video,
            VideoTimes.Select(Function(v) "QuickTime:" & v).Concat({"Keys:CreationDate"}),
            {"ExifIFD:DateTimeOriginal", "ExifIFD:CreateDate", "IFD0:ModifyDate", "XMP-exif:DateTimeOriginal", "XMP-photoshop:DateCreated", "XMP-xmp:CreateDate", "XMP-xmp:ModifyDate", "XMP-exif:DateTimeDigitized", "PNG:CreationTime"})
        For Each t In tags.Concat(have.Keys.Where(Function(k) Regex.IsMatch(k, "^Track\d+:(Track|Media)(Create|Modify)Date$")).Select(Function(k) "QuickTime:" & k.Substring(k.IndexOf(":"c) + 1))).Distinct().ToArray()
            Dim old As String = Nothing
            If Not have.TryGetValue(t, old) Then
                Dim tail = t.Substring(t.IndexOf(":"c) + 1)
                Dim k = have.Keys.FirstOrDefault(Function(x) x.StartsWith("Track") AndAlso x.EndsWith(":" & tail))
                If t.StartsWith("QuickTime:") AndAlso k IsNot Nothing Then old = have(k) Else Continue For
            End If
            Dim o As TimeSpan? = Nothing
            Dim d = MetaReader.ParseDate(old, o)
            If d Is Nothing Then Continue For
            Dim moved As DateTime
            Try
                moved = d.Value.AddSeconds(seconds)
            Catch ex As ArgumentOutOfRangeException
                Continue For
            End Try
            If moved.Year < 1905 Then Continue For
            Dim zone = ""
            If o.HasValue Then
                If t.StartsWith("QuickTime:") Then
                    ' shown in this PC's zone, which may change between summer and winter: the move is on the real time
                    Dim utc = d.Value - o.Value
                    moved = utc.AddSeconds(seconds) : o = TimeSpan.Zero
                End If
                zone = If(o.Value < TimeSpan.Zero, "-", "+") & o.Value.Duration().ToString("hh\:mm", Inv)
            End If
            a.Add($"-{t}={moved.ToString("yyyy:MM:dd HH:mm:ss", Inv)}{zone}")
        Next
        If a.Any(Function(x) x.StartsWith("-IPTC")) Then Return
        Dim id As String = Nothing, it As String = Nothing, io As TimeSpan? = Nothing
        If format.Kind = MediaKind.Image AndAlso have.TryGetValue("IPTC:DateCreated", id) AndAlso have.TryGetValue("IPTC:TimeCreated", it) Then
            Dim d = MetaReader.ParseDate(id & " " & it, io)
            If d.HasValue Then
                Dim moved = d.Value.AddSeconds(seconds)
                a.Add("-IPTC:DateCreated=" & moved.ToString("yyyy:MM:dd", Inv))
                a.Add("-IPTC:TimeCreated=" & moved.ToString("HH:mm:ss", Inv) & If(io.HasValue, If(io.Value < TimeSpan.Zero, "-", "+") & io.Value.Duration().ToString("hh\:mm", Inv), ""))
            End If
        End If
    End Sub

    Private Shared Sub SetText(a As List(Of String), has As Func(Of String, Boolean), format As MediaFormat, f As TextField, v As String)
        If format.Kind = MediaKind.Video Then
            Dim name = {"Artist", "Copyright", "Title", "Description", "Make", "Model"}(f)
            Dim groups = If(f = TextField.Make OrElse f = TextField.Model, {"Keys"}, {"ItemList", "Keys"})
            For Each g In groups : a.Add($"-{g}:{name}={v}") : Next
            For Each g In {"UserData", "ItemList", "Keys"}
                If Not groups.Contains(g) AndAlso has($"{g}:{name}") Then a.Add($"-{g}:{name}={v}")
                If f = TextField.Author AndAlso has($"{g}:Author") Then a.Add($"-{g}:Author={v}")
            Next
            If f = TextField.Title AndAlso has("Keys:DisplayName") Then a.Add($"-Keys:DisplayName={v}")
            Return
        End If
        Dim exif = {"IFD0:Artist", "IFD0:Copyright", "", "IFD0:ImageDescription", "IFD0:Make", "IFD0:Model"}(f)
        Dim xmp = {"XMP-dc:Creator", "XMP-dc:Rights", "XMP-dc:Title", "XMP-dc:Description", "XMP-tiff:Make", "XMP-tiff:Model"}(f)
        Dim iptc = {"IPTC:By-line", "IPTC:CopyrightNotice", "IPTC:ObjectName", "IPTC:Caption-Abstract", "", ""}(f)
        If exif <> "" AndAlso Not format.XmpOnly Then a.Add($"-{exif}={v}")
        If has(xmp) OrElse exif = "" OrElse format.XmpOnly Then a.Add($"-{xmp}={v}")
        If iptc <> "" AndAlso has(iptc) Then a.Add("-IPTC:CodedCharacterSet=UTF8") : a.Add($"-{iptc}={v}")
        If f = TextField.Title AndAlso has("IFD0:XPTitle") Then a.Add($"-IFD0:XPTitle={v}")
        If f = TextField.Author AndAlso has("IFD0:XPAuthor") Then a.Add($"-IFD0:XPAuthor={v}")
        If f = TextField.Author AndAlso has("XMP-tiff:Artist") Then a.Add($"-XMP-tiff:Artist={v}")
    End Sub
End Class

''' <summary>
''' Motion photos carry a small MP4 after the picture, with its own copy of the location. It is changed in place, without
''' moving anything: rewritten when the new text fits, otherwise blanked.
''' </summary>
Public Module MotionPhoto
    Public Function Patch(file As String, p As GeoPoint) As Boolean
        If New FileInfo(file).Length > 300L * 1024 * 1024 Then Return False
        Dim b = IO.File.ReadAllBytes(file)
        Dim start = FindVideo(b)
        If start < 0 Then Return False
        Dim changed = Walk(b, start, b.Length, p, 0)
        If changed Then
            ' same length: only the bytes change
            Using s = New FileStream(file, FileMode.Open, FileAccess.Write)
                s.Write(b, 0, b.Length)
            End Using
        End If
        Return changed
    End Function

    ''' <summary>Where the MP4 inside a photo starts, or -1.</summary>
    Public Function FindVideo(b As Byte()) As Integer
        Dim i = 16
        Do
            Dim k = b.AsSpan(i).IndexOf(Encoding.ASCII.GetBytes("ftyp"))
            If k < 0 Then Return -1
            Dim at = i + k - 4
            Dim size = U32(b, at)
            If size >= 16 AndAlso size <= 256 AndAlso at + size + 8 <= b.Length AndAlso HasMoov(b, at) Then Return at
            i = i + k + 4
        Loop
    End Function

    Private Function HasMoov(b As Byte(), start As Integer) As Boolean
        Dim pos As Long = start
        Do While pos + 8 <= b.Length
            Dim size = BoxSize(b, CInt(pos))
            If size < 8 Then Return False
            If Name(b, CInt(pos)) = "moov" Then Return pos + size <= b.Length
            pos += size
        Loop
        Return False
    End Function

    Private Function U32(b As Byte(), i As Integer) As Long
        Return (CLng(b(i)) << 24) Or (CLng(b(i + 1)) << 16) Or (CLng(b(i + 2)) << 8) Or b(i + 3)
    End Function

    Private Function BoxSize(b As Byte(), i As Integer) As Long
        Dim n = U32(b, i)
        If n = 0 Then Return b.Length - i
        If n = 1 Then Return If(i + 16 <= b.Length, (U32(b, i + 8) << 32) Or U32(b, i + 12), 0)
        Return n
    End Function

    Private Function Name(b As Byte(), i As Integer) As String
        Return Encoding.Latin1.GetString(b, i + 4, 4)
    End Function

    Private Function Walk(b As Byte(), from As Long, [to] As Long, p As GeoPoint, depth As Integer) As Boolean
        Dim changed = False, pos = from
        Do While pos + 8 <= [to]
            Dim at = CInt(pos), size = BoxSize(b, at)
            If size < 8 OrElse pos + size > [to] Then Exit Do
            Dim n = Name(b, at)
            If depth < 4 AndAlso (n = "moov" OrElse n = "trak" OrElse n = "udta") Then
                If Walk(b, pos + 8, pos + size, p, depth + 1) Then changed = True
            ElseIf n = "©xyz" OrElse n = "loci" Then
                Dim room = CInt(size) - 8, fresh As Byte() = {}
                If p IsNot Nothing AndAlso n = "©xyz" Then
                    Dim t = p.Lat.ToString("+00.0000;-00.0000", CultureInfo.InvariantCulture) & p.Lon.ToString("+000.0000;-000.0000", CultureInfo.InvariantCulture) & "/"
                    fresh = {CByte(0), CByte(t.Length), CByte(&H15), CByte(&HC7)}.Concat(Encoding.ASCII.GetBytes(t)).ToArray()
                End If
                If fresh.Length > room Then fresh = {}
                Dim old = b.AsSpan(at + 8, room).ToArray()
                Array.Clear(b, at + 8, room)
                fresh.CopyTo(b, at + 8)
                If fresh.Length = 0 Then Encoding.ASCII.GetBytes("free").CopyTo(b, at + 4) : changed = True Else changed = changed OrElse Not b.AsSpan(at + 8, room).SequenceEqual(old)
            End If
            pos += size
        Loop
        Return changed
    End Function
End Module
