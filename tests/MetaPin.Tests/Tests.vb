Imports System.IO
Imports System.Text
Imports System.Threading.Tasks
Imports Xunit

Public Class CoordsTests
    Private Shared Sub Same(text As String, lat As Double, lon As Double)
        Dim link As String = Nothing
        Dim p = Coords.Parse(text, link)
        Assert.True(p IsNot Nothing, "not understood: " & text)
        Assert.InRange(p.Lat, lat - 0.00002, lat + 0.00002)
        Assert.InRange(p.Lon, lon - 0.00002, lon + 0.00002)
    End Sub

    <Fact> Public Sub Texts()
        Same("37.9755, 23.7348", 37.9755, 23.7348)
        Same("37.9755 23.7348", 37.9755, 23.7348)
        Same("37,9755 23,7348", 37.9755, 23.7348)
        Same("37,9755; 23,7348", 37.9755, 23.7348)
        Same("37,9755, 23,7348", 37.9755, 23.7348)
        Same("-33.8568, 151.2153", -33.8568, 151.2153)
        Same("−33.8568, 151.2153", -33.8568, 151.2153)
        Same("37°58'31.8""N 23°44'05.3""E", 37.97550, 23.73481)
        Same("37° 58′ 31.8″ Β, 23° 44′ 5.3″ Α", 37.97550, 23.73481)
        Same("33°51'24""S 151°12'55""E", -33.85667, 151.21528)
        Same("33°51'24""Ν 151°12'55""Δ", -33.85667, -151.21528)
        Same("N 37.9755 E 23.7348", 37.9755, 23.7348)
        Same("E 23.7348 N 37.9755", 37.9755, 23.7348)
        Same("37 58.53 N 23 44.088 E", 37.9755, 23.7348)
    End Sub

    <Fact> Public Sub Links()
        Same("https://www.google.com/maps/place/Acropolis/@37.9715,23.7257,17z/data=!3m1!4b1!4m6!3d37.9715323!4d23.7257492", 37.97153, 23.72575)
        Same("https://www.google.com/maps/@37.9715,23.7257,17z", 37.9715, 23.7257)
        Same("https://maps.google.com/?q=37.9715,23.7257", 37.9715, 23.7257)
        Same("https://www.google.com/maps/search/?api=1&query=37.9715%2C23.7257", 37.9715, 23.7257)
        Same("https://maps.apple.com/?ll=37.9715,23.7257", 37.9715, 23.7257)
        Same("https://www.openstreetmap.org/#map=17/37.9715/23.7257", 37.9715, 23.7257)
        Same("https://www.openstreetmap.org/?mlat=37.9715&mlon=23.7257#map=5/1.0/2.0", 37.9715, 23.7257)
        Same("https://www.bing.com/maps?cp=37.9715~23.7257&lvl=16", 37.9715, 23.7257)
        Same("geo:37.9715,23.7257?z=12", 37.9715, 23.7257)
        Same("Look: https://maps.google.com/?q=37.9715,23.7257", 37.9715, 23.7257)
        Dim link As String = Nothing
        Assert.Null(Coords.Parse("https://maps.app.goo.gl/AbC123xyz", link))
        Assert.Equal("https://maps.app.goo.gl/AbC123xyz", link)
    End Sub

    <Fact> Public Sub NotPlaces()
        Dim link As String = Nothing
        For Each t In {"", "Athens", "Ermou 15, 10563", "12", "95, 23", "37.9, 191", "0, 0", "37 61 0 N 23 0 0 E", "1 2 3", "Section 9, 15 Main St", "37N 12N"}
            Assert.True(Coords.Parse(t, link) Is Nothing, t)
            Assert.Null(link)
        Next
    End Sub

    <Fact> Public Sub Dms()
        Assert.Equal("37°58'31.8""N  23°44'05.3""E", Coords.FormatDms(New GeoPoint(37.9755, 23.734806)))
        Assert.Equal("38°00'00.0""S  24°00'00.0""W", Coords.FormatDms(New GeoPoint(-37.99999999, -23.99999999)))
    End Sub
End Class

Public Class UpdateTests
    <Fact> Public Sub Versions()
        Assert.True(UpdateLogic.IsNewer(UpdateLogic.ParseVersion("1.10.0"), New Version(1, 9, 9, 0)))
        Assert.False(UpdateLogic.IsNewer(UpdateLogic.ParseVersion("v1.0.0"), New Version(1, 0, 0, 0)))
        Assert.Equal(New String("a"c, 64), UpdateLogic.HashFromSums(New String("A"c, 64) & "  MetaPin-win-x64.zip" & vbLf, "MetaPin-win-x64.zip"))
    End Sub
End Class

Public Class GpxTests
    Private Shared Function Track() As GpxTrack
        Dim x = "<?xml version=""1.0""?><gpx xmlns=""http://www.topografix.com/GPX/1/1""><trk><name>Walk</name><trkseg>" &
            "<trkpt lat=""38.0"" lon=""23.0""><ele>100</ele><time>2026-05-01T10:00:00Z</time></trkpt>" &
            "<trkpt lat=""38.2"" lon=""23.4""><ele>200</ele><time>2026-05-01T10:10:00Z</time></trkpt>" &
            "<trkpt lat=""39.0"" lon=""24.0""><time>2026-05-01T15:00:00+02:00</time></trkpt><trkpt lat=""1"" lon=""1""/></trkseg></trk></gpx>"
        Return GpxTrack.Parse(New MemoryStream(Encoding.UTF8.GetBytes(x)))
    End Function

    <Fact> Public Sub Finds()
        Dim t = Track(), u = Function(h As Integer, m As Integer) New DateTime(2026, 5, 1, h, m, 0, DateTimeKind.Utc)
        Assert.Equal(3, t.Points.Count)
        Assert.Equal("Walk", t.Name)
        Dim p = t.Locate(u(10, 5), 600)
        Assert.Equal(38.1, p.Lat, 6) : Assert.Equal(23.2, p.Lon, 6) : Assert.Equal(150, p.Alt.Value, 6)
        Assert.Equal(38.2, t.Locate(u(10, 15), 600).Lat, 6)      ' long gap: the nearest point
        Assert.Null(t.Locate(u(11, 30), 600))
        Assert.Equal(39, t.Locate(u(12, 55), 600).Lat, 6)
        Assert.Equal(38, t.Locate(u(9, 55), 600).Lat, 6)
        Assert.Null(t.Locate(u(9, 0), 600))
    End Sub
End Class

Public Class FileTests
    Implements IDisposable

    Private ReadOnly _dir As String
    Private ReadOnly _tool As New ExifTool
    Private ReadOnly _reader As MetaReader
    Private ReadOnly _editor As Editor
    Private ReadOnly _set As New AppSettings
    Private Shared ReadOnly Athens As New GeoPoint(37.971532, 23.725749, 156.5, 90)
    Private Shared ReadOnly Sydney As New GeoPoint(-33.856784, 151.215297)
    Private Shared ReadOnly Rio As New GeoPoint(-22.951916, -43.210487, -3.25)
    Private Shared ReadOnly Writable As String() = {"a.jpg", "a.png", "a.webp", "a.tif", "a.gif", "a.mp4", "a.mov", "QuickTime.heic", "Mini.avif", "Canon.jpg"}

    Public Sub New()
        ' EXIFTOOL = "perl /path/exiftool" on Linux; the Windows tool of the app otherwise
        Dim cmd = Environment.GetEnvironmentVariable("EXIFTOOL")
        ExifTool.Command = If(cmd = "" OrElse cmd Is Nothing, {Path.Combine(Root(), "MetaPin", "tools", "exiftool", "exiftool.exe")}, cmd.Split(" "c))
        ' Greek letters, a space, "%", brackets and an apostrophe in the folder name
        _dir = Path.Combine(Path.GetTempPath(), "metapin " & Guid.NewGuid().ToString("N"), "Διακοπές 100%d [α]'s")
        Directory.CreateDirectory(_dir)
        Paths.BaseDir = Path.Combine(Path.GetDirectoryName(_dir), "app")
        Directory.CreateDirectory(Paths.BaseDir)
        _reader = New MetaReader(_tool)
        _editor = New Editor(_tool, New History)
    End Sub

    Private Shared Function Root() As String
        Dim d = AppContext.BaseDirectory
        Do Until Directory.Exists(Path.Combine(d, "tests", "Fixtures")) : d = Path.GetDirectoryName(d) : Loop
        Return d
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        _tool.Dispose()
        Try
            Directory.Delete(Path.GetDirectoryName(_dir), True)
        Catch
        End Try
    End Sub

    Private Function Fixture(name As String, Optional prefix As String = "φωτό ") As String
        Dim f = Path.Combine(_dir, prefix & name)
        File.Copy(Path.Combine(Root(), "tests", "Fixtures", name), f, True)
        Return f
    End Function

    Private Async Function Read(file As String) As Task(Of MediaFile)
        Dim m As New MediaFile(file, MediaFormat.ForFile(file))
        Await _reader.ReadAsync({m})
        Return m
    End Function

    Private Async Function Apply(file As String, e As MetaEdit, Optional copy As Boolean = False) As Task(Of EditResult)
        Dim r = Await _editor.ApplyAsync(file, e, copy, _set)
        Assert.True(r.Ok, Path.GetFileName(file) & ": " & r.Status.ToString() & " " & r.Detail)
        Return r
    End Function

    Private Shared Sub Near(want As GeoPoint, got As GeoPoint, name As String)
        Assert.True(got IsNot Nothing, name & ": no location")
        Assert.True(Math.Abs(want.Lat - got.Lat) < 0.00002 AndAlso Math.Abs(want.Lon - got.Lon) < 0.00002, $"{name}: {Coords.Format(got)}")
        Assert.Equal(want.Alt.HasValue, got.Alt.HasValue)
        If want.Alt.HasValue Then Assert.Equal(want.Alt.Value, got.Alt.Value, 1)
    End Sub

    <Fact> Public Async Function LocationEveryFormat() As Task
        For Each n In Writable
            Dim f = Fixture(n)
            Dim wrote = New DateTime(2020, 3, 4, 5, 6, 8, DateTimeKind.Utc)
            File.SetLastWriteTimeUtc(f, wrote)
            For Each p In {Athens, Sydney, Rio}
                Assert.Equal(EditStatus.Changed, (Await Apply(f, MetaEdit.Location(p))).Status)
                Dim m = Await Read(f)
                Near(p, m.Point, n)
                If Not m.IsVideo Then Assert.Equal(p.Direction, m.Point.Direction)
            Next
            Assert.Equal(wrote, File.GetLastWriteTimeUtc(f))
            Dim r = Await Apply(f, MetaEdit.NoLocation())
            Assert.Equal(EditStatus.Changed, r.Status)
            Assert.False(r.Leftover, n)
            Assert.Null((Await Read(f)).Point)
            Assert.Empty(Directory.GetFiles(_dir, "~metapin*"))
        Next
    End Function

    <Fact> Public Async Function PictureDataStaysTheSame() As Task
        For Each n In Writable
            Dim f = Fixture(n), before = Await DataHash(f)
            Await Apply(f, MetaEdit.Location(Athens))
            Await Apply(f, New MetaEdit With {.DateMode = DateAction.SetTime, .Time = New DateTime(2026, 1, 2, 3, 4, 5)})
            Assert.Equal(before, Await DataHash(f))
        Next
    End Function

    ''' <summary>Hash of the picture or video data alone, without metadata.</summary>
    Private Async Function DataHash(f As String) As Task(Of String)
        Return (Await _tool.RunAsync({"-s3", "-ImageDataHash", "-api", "RequestAll=0", f})).Text().Trim()
    End Function

    <Fact> Public Async Function UndoPutsTheOriginalBack() As Task
        Dim f = Fixture("Canon.jpg"), before = File.ReadAllBytes(f)
        Dim a = Await Apply(f, MetaEdit.Location(Athens))
        Dim b = Await Apply(f, MetaEdit.Location(Sydney))
        Assert.False(_editor.History.CanUndo(_editor.History.Find(a.HistoryId)))    ' only the newest first
        _editor.History.Undo(b.HistoryId)
        Near(Athens, (Await Read(f)).Point, "undo")
        _editor.History.Undo(a.HistoryId)
        Assert.Equal(before, File.ReadAllBytes(f))
        Assert.Throws(Of IOException)(Sub() _editor.History.Undo(a.HistoryId))
        Assert.Equal(0, _editor.History.BackupBytes())
    End Function

    <Fact> Public Async Function CopyLeavesTheOriginal() As Task
        Dim f = Fixture("a.jpg"), before = File.ReadAllBytes(f)
        Dim r = Await Apply(f, MetaEdit.Location(Athens), True), r2 = Await Apply(f, MetaEdit.Location(Athens), True)
        Assert.Equal(EditStatus.Copied, r.Status)
        Assert.EndsWith("a_MetaPin.jpg", r.Output)
        Assert.EndsWith("a_MetaPin2.jpg", r2.Output)
        Assert.Equal(before, File.ReadAllBytes(f))
        Near(Athens, (Await Read(r.Output)).Point, "copy")
    End Function

    <Fact> Public Async Function KeepsWhatWasNotTyped() As Task
        For Each n In {"a.jpg", "a.gif", "QuickTime.heic"}
            Dim f = Fixture(n)
            Await Apply(f, MetaEdit.Location(Athens))
            Await Apply(f, New MetaEdit With {.Gps = GpsAction.SetPoint, .Point = Sydney, .KeepDirection = True})
            Dim p = (Await Read(f)).Point
            Assert.Null(p.Alt)
            Assert.Equal(90, p.Direction.Value)
            Await Apply(f, MetaEdit.Location(Athens))
            Await Apply(f, New MetaEdit With {.Gps = GpsAction.SetPoint, .Point = New GeoPoint(Athens.Lat, Athens.Lon, Nothing, 45), .KeepAltitude = True})
            p = (Await Read(f)).Point
            Assert.Equal(156.5, p.Alt.Value, 1)
            Assert.Equal(45, p.Direction.Value)
        Next
    End Function

    <Fact> Public Async Function Dates() As Task
        For Each n In Writable
            Dim f = Fixture(n)
            Await Apply(f, New MetaEdit With {.DateMode = DateAction.SetTime, .Time = New DateTime(2026, 2, 27, 23, 30, 5), .Offset = TimeSpan.FromHours(3)})
            Dim m = Await Read(f)
            Assert.True(m.Taken.HasValue, n)
            Assert.Equal(New DateTime(2026, 2, 27, 23, 30, 5), m.Taken.Value)
            Assert.Equal(TimeSpan.FromHours(3), m.Offset.Value)
            Await Apply(f, New MetaEdit With {.DateMode = DateAction.Shift, .ShiftSeconds = 2 * 86400 + 3600 + 1})
            Assert.Equal(New DateTime(2026, 3, 2, 0, 30, 6), (Await Read(f)).Taken.Value)
            Await Apply(f, New MetaEdit With {.DateMode = DateAction.Shift, .ShiftSeconds = -400 * 86400L})
            Assert.Equal(New DateTime(2026, 3, 2, 0, 30, 6).AddDays(-400), (Await Read(f)).Taken.Value)
        Next
    End Function

    <Fact> Public Async Function VideoTimeIsStoredInUtc() As Task
        Dim f = Fixture("a.mp4")
        Await Apply(f, New MetaEdit With {.DateMode = DateAction.SetTime, .Time = New DateTime(2026, 7, 1, 12, 0, 0), .Offset = TimeSpan.FromHours(3)})
        Dim t = (Await _tool.RunAsync({"-api", "QuickTimeUTC=0", "-s3", "-QuickTime:CreateDate", "-QuickTime:MediaCreateDate", f})).Text()
        Assert.Equal("2026:07:01 09:00:00|2026:07:01 09:00:00", t.Trim().Replace(vbCr, "").Replace(vbLf, "|"))
        Await Apply(f, New MetaEdit With {.DateMode = DateAction.Shift, .ShiftSeconds = -86400 * 180L})
        t = (Await _tool.RunAsync({"-api", "QuickTimeUTC=0", "-s3", "-QuickTime:CreateDate", "-QuickTime:MediaCreateDate", f})).Text()
        Assert.Equal("2026:01:02 09:00:00|2026:01:02 09:00:00", t.Trim().Replace(vbCr, "").Replace(vbLf, "|"))
    End Function

    <Fact> Public Async Function Texts() As Task
        Dim values As New Dictionary(Of TextField, String) From {{TextField.Author, "Γιώργος Π."}, {TextField.Copyright, "© 2026 ""Me"" $x @y #z"}, {TextField.Title, "Ηλιοβασίλεμα"},
            {TextField.Description, "Line one" & vbCrLf & "Γραμμή δύο \ 50% $HOME"}, {TextField.Make, "Xiaomi"}, {TextField.Model, "17 Ultra"}}
        For Each n In Writable
            Dim f = Fixture(n)
            Await Apply(f, New MetaEdit With {.Text = New Dictionary(Of TextField, String)(values)})
            Dim m = Await Read(f)
            For Each kv In values
                Assert.True(kv.Value.Replace(vbCrLf, vbLf) = m.GetText(kv.Key), $"{n} {kv.Key}: [{m.GetText(kv.Key)}]")
            Next
            Await Apply(f, New MetaEdit With {.Text = values.ToDictionary(Function(x) x.Key, Function(x) "")})
            m = Await Read(f)
            For Each kv In values : Assert.True(m.GetText(kv.Key) = "", $"{n} {kv.Key} stayed: {m.GetText(kv.Key)}") : Next
        Next
    End Function

    <Fact> Public Async Function StripAll() As Task
        For Each n In Writable
            Dim f = Fixture(n), hash = Await DataHash(f)
            Await Apply(f, MetaEdit.Location(Athens))
            Await Apply(f, New MetaEdit With {.Text = New Dictionary(Of TextField, String) From {{TextField.Author, "Someone"}}})
            Await Apply(f, New MetaEdit With {.StripAll = True})
            Dim m = Await Read(f)
            Assert.True(m.Point Is Nothing AndAlso m.Text.Count = 0, n & " " & String.Join(",", m.Text.Values))
            If Not m.IsVideo Then Assert.True(m.Taken Is Nothing, n)
            Assert.Equal(hash, Await DataHash(f))
        Next
    End Function

    <Fact> Public Async Function AnyTag() As Task
        Dim f = Fixture("Canon.jpg")
        Await Apply(f, New MetaEdit With {.Raw = New Dictionary(Of String, String) From {{"ExifIFD:ISO", "400"}, {"ExifIFD:UserComment", "Σχόλιο"}}})
        Dim rows = Await _reader.AllTagsAsync(f)
        Assert.Equal("400", rows.First(Function(x) x.Group = "ExifIFD" AndAlso x.Name = "ISO").Value)
        Assert.Equal("Σχόλιο", rows.First(Function(x) x.Name = "UserComment").Value)
        Await Apply(f, New MetaEdit With {.Raw = New Dictionary(Of String, String) From {{"ExifIFD:ISO", ""}}})
        Assert.DoesNotContain(Await _reader.AllTagsAsync(f), Function(x) x.Group = "ExifIFD" AndAlso x.Name = "ISO")
        Dim r = Await _editor.ApplyAsync(f, New MetaEdit With {.Raw = New Dictionary(Of String, String) From {{"Composite:Megapixels", "5"}}}, False, _set)
        Assert.Equal(EditStatus.Failed, r.Status)
        Assert.NotEqual("", r.Detail)
    End Function

    <Fact> Public Async Function ReadOnlyFormatsAndBadFiles() As Task
        Dim f = Fixture("a.mkv")
        Dim m = Await Read(f)
        Assert.Equal(160, m.Width)
        Assert.Equal(1, m.Seconds, 1)
        Assert.Equal(EditStatus.NotSupported, (Await _editor.ApplyAsync(f, MetaEdit.Location(Athens), False, _set)).Status)
        Dim bad = Path.Combine(_dir, "bad.jpg")
        File.WriteAllText(bad, "this is not a picture")
        Assert.NotEqual("", (Await Read(bad)).ReadError)
        Dim r = Await _editor.ApplyAsync(bad, MetaEdit.Location(Athens), False, _set)
        Assert.Equal(EditStatus.Failed, r.Status)
        Assert.Equal("this is not a picture", File.ReadAllText(bad))
        Assert.Equal(EditStatus.Failed, (Await _editor.ApplyAsync(Path.Combine(_dir, "gone.jpg"), MetaEdit.Location(Athens), False, _set)).Status)
        Assert.Empty(Directory.GetFiles(_dir, "~metapin*"))
    End Function

    <Fact> Public Async Function MotionPhotoClip() As Task
        ' a photo with a video behind it, the way phones store motion photos
        Dim v = Fixture("a.mp4", "clip ")
        Await Apply(v, MetaEdit.Location(Athens))
        Dim f = Fixture("a.jpg")
        File.WriteAllBytes(f, File.ReadAllBytes(f).Concat(File.ReadAllBytes(v)).ToArray())
        Await Apply(f, MetaEdit.Location(Sydney))
        Assert.Contains("-33.8568+151.2153/", Encoding.Latin1.GetString(File.ReadAllBytes(f)))
        Near(Sydney, (Await Read(f)).Point, "motion")
        Await Apply(f, MetaEdit.NoLocation())
        Dim all = Encoding.Latin1.GetString(File.ReadAllBytes(f))
        Assert.DoesNotContain("©xyz", all)
        Assert.True(MotionPhoto.FindVideo(File.ReadAllBytes(f)) > 0)
    End Function

    <Fact> Public Async Function CleanCopies() As Task
        Dim f = Fixture("Canon.jpg"), out = Path.Combine(_dir, "καθαρά")
        Directory.CreateDirectory(out)
        Await Apply(f, MetaEdit.Location(Athens))
        Dim r = Await _editor.CleanCopyAsync(f, out, False)
        Dim m = Await Read(r.Output)
        Assert.Null(m.Point)
        Assert.Equal("Canon", m.GetText(TextField.Make))
        Near(Athens, (Await Read(f)).Point, "original")
        r = Await _editor.CleanCopyAsync(f, out, True)
        Assert.Equal("", (Await Read(r.Output)).GetText(TextField.Make))
        r = Await _editor.CleanCopyAsync(Fixture("a.png"), out, False)     ' nothing to clean: still a copy
        Assert.True(File.Exists(r.Output))
    End Function

    ''' <summary>Optional: SAMPLES = a folder of real camera files.</summary>
    <Fact> Public Async Function RealFiles() As Task
        Dim src = Environment.GetEnvironmentVariable("SAMPLES")
        If src Is Nothing OrElse src = "" Then Return
        Dim report As New StringBuilder, n = 0, bad = 0
        _set.Backups = False
        For Each s In src.Split(":"c).SelectMany(Function(d) Directory.GetFiles(d, "*", SearchOption.AllDirectories)).Where(Function(x) Not x.Contains("/.git/") AndAlso MediaFormat.ForFile(x) IsNot Nothing AndAlso MediaFormat.ForFile(x).Writable)
            Dim f = Path.Combine(_dir, "s" & Path.GetExtension(s))
            File.Copy(s, f, True)
            Dim m = Await Read(f)
            If m.ReadError <> "" Then report.AppendLine("unreadable  " & s) : Continue For
            n += 1
            Dim problem = "", h = Await DataHash(f), makers = (Await _reader.AllTagsAsync(f)).Count
            Dim r = Await _editor.ApplyAsync(f, MetaEdit.Location(Rio), False, _set)
            If Not r.Ok Then
                problem = "set: " & r.Detail
            Else
                Dim g = (Await Read(f)).Point
                If g Is Nothing OrElse Math.Abs(g.Lat - Rio.Lat) > 0.00002 OrElse g.Alt Is Nothing OrElse Math.Abs(g.Alt.Value + 3.25) > 0.1 Then problem = "location or altitude differs " & g?.Alt
                If (Await DataHash(f)) <> h Then problem &= " picture data changed"
                If (Await _reader.AllTagsAsync(f)).Count < makers - 12 Then problem &= " tags lost"
                r = Await _editor.ApplyAsync(f, MetaEdit.NoLocation(), False, _set)
                If Not r.Ok Then problem &= " remove: " & r.Detail Else If r.Leftover Then problem &= " leftover location"
                r = Await _editor.ApplyAsync(f, New MetaEdit With {.DateMode = DateAction.SetTime, .Time = New DateTime(2026, 5, 6, 7, 8, 9)}, False, _set)
                Dim taken = (Await Read(f)).Taken
                If Not r.Ok OrElse taken Is Nothing OrElse taken.Value <> New DateTime(2026, 5, 6, 7, 8, 9) Then problem &= " date " & r.Detail & " " & taken?.ToString()
                If (Await DataHash(f)) <> h Then problem &= " picture data changed (date)"
            End If
            If problem <> "" Then bad += 1 : report.AppendLine("PROBLEM " & s & " → " & problem)
        Next
        report.AppendLine($"{n} files, {bad} with problems")
        File.WriteAllText("/tmp/samples.txt", report.ToString())
    End Function
End Class
