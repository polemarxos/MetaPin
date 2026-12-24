Imports System.Collections.Concurrent
Imports System.Globalization
Imports System.IO
Imports System.Net.Http
Imports System.Text.Json
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks

Public Class FoundPlace
    Public Property Name As String
    Public Property Detail As String
    Public Property Point As GeoPoint
End Class

''' <summary>Addresses, place search, altitude and map links. All optional, all need the internet.</summary>
Public Module Geo
    Private ReadOnly Inv As CultureInfo = CultureInfo.InvariantCulture
    Private ReadOnly _http As HttpClient = Client(True)
    Private ReadOnly _plain As HttpClient = Client(False)
    Private ReadOnly _addresses As New ConcurrentDictionary(Of String, String)
    Private ReadOnly _turn As New SemaphoreSlim(1, 1)
    Private _last As DateTime = DateTime.MinValue

    Public ReadOnly Property Agent As String = "MetaPin/" & GetType(Geo).Assembly.GetName().Version.ToString(3) & " (Windows; github.com/polemarxos/MetaPin)"

    Private Function Client(follow As Boolean) As HttpClient
        Dim c As New HttpClient(New HttpClientHandler With {.AllowAutoRedirect = follow}) With {.Timeout = TimeSpan.FromSeconds(15)}
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "MetaPin/" & GetType(Geo).Assembly.GetName().Version.ToString(3) & " (Windows; github.com/polemarxos/MetaPin)")
        Return c
    End Function

    Public Function GetBytesAsync(url As String, ct As CancellationToken) As Task(Of Byte())
        Return _http.GetByteArrayAsync(url, ct)
    End Function

    ''' <summary>Nominatim allows one request per second.</summary>
    Private Async Function NominatimAsync(path As String, ct As CancellationToken) As Task(Of JsonDocument)
        Await _turn.WaitAsync(ct).ConfigureAwait(False)
        Try
            Dim wait = TimeSpan.FromMilliseconds(1100) - (DateTime.UtcNow - _last)
            If wait > TimeSpan.Zero Then Await Task.Delay(wait, ct).ConfigureAwait(False)
            _last = DateTime.UtcNow
            Dim url = "https://nominatim.openstreetmap.org" & path & "&format=jsonv2&accept-language=" & If(Lang.Greek, "el,en", "en")
            Return JsonDocument.Parse(Await _http.GetStringAsync(url, ct).ConfigureAwait(False))
        Finally
            _turn.Release()
        End Try
    End Function

    Private Function Num(v As Double) As String
        Return v.ToString("0.######", Inv)
    End Function

    ''' <summary>A short address, or "" (no network, nothing there).</summary>
    Public Async Function AddressAsync(p As GeoPoint, ct As CancellationToken) As Task(Of String)
        Dim key = Coords.Format(p) & Lang.Greek
        Dim known As String = Nothing
        If _addresses.TryGetValue(key, known) Then Return known
        Try
            Using d = Await NominatimAsync($"/reverse?zoom=17&lat={Num(p.Lat)}&lon={Num(p.Lon)}", ct).ConfigureAwait(False)
                Dim v As JsonElement = Nothing
                Dim a = If(d.RootElement.TryGetProperty("display_name", v), String.Join(", ", v.GetString().Split(", ").Take(4)), "")
                _addresses(key) = a
                Return a
            End Using
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is JsonException
            Return ""
        End Try
    End Function

    ''' <summary>Places with this name, those near the given spot first.</summary>
    Public Async Function SearchAsync(q As String, near As GeoPoint, ct As CancellationToken) As Task(Of List(Of FoundPlace))
        Dim box = If(near Is Nothing, "", $"&viewbox={Num(near.Lon - 2)},{Num(near.Lat + 2)},{Num(near.Lon + 2)},{Num(near.Lat - 2)}")
        Dim list As New List(Of FoundPlace)
        Using d = Await NominatimAsync("/search?limit=8&q=" & Uri.EscapeDataString(q) & box, ct).ConfigureAwait(False)
            For Each o In d.RootElement.EnumerateArray()
                Dim lat, lon As Double
                If Not Double.TryParse(o.GetProperty("lat").GetString(), NumberStyles.Float, Inv, lat) OrElse Not Double.TryParse(o.GetProperty("lon").GetString(), NumberStyles.Float, Inv, lon) Then Continue For
                Dim parts = o.GetProperty("display_name").GetString().Split(", ")
                Dim n As JsonElement = Nothing
                Dim name = If(o.TryGetProperty("name", n) AndAlso n.GetString() <> "", n.GetString(), parts(0))
                list.Add(New FoundPlace With {.Name = name, .Detail = String.Join(", ", parts.Skip(1).Take(3)), .Point = New GeoPoint(lat, lon)})
            Next
        End Using
        Return list
    End Function

    ''' <summary>Ground height in metres (Open-Meteo, Copernicus DEM), or Nothing.</summary>
    Public Async Function AltitudeAsync(p As GeoPoint, ct As CancellationToken) As Task(Of Double?)
        Try
            Using d = JsonDocument.Parse(Await _http.GetStringAsync($"https://api.open-meteo.com/v1/elevation?latitude={Num(p.Lat)}&longitude={Num(p.Lon)}", ct).ConfigureAwait(False))
                Dim v = d.RootElement.GetProperty("elevation")(0)
                Return If(v.ValueKind = JsonValueKind.Number, v.GetDouble(), CType(Nothing, Double?))
            End Using
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is JsonException OrElse TypeOf ex Is KeyNotFoundException
            Return Nothing
        End Try
    End Function

    ''' <summary>Follows a short map link (maps.app.goo.gl …) to the place it points at, or Nothing.</summary>
    Public Async Function ResolveAsync(link As String, ct As CancellationToken) As Task(Of GeoPoint)
        Dim u As Uri = Nothing
        If Not Uri.TryCreate(link, UriKind.Absolute, u) Then Return Nothing
        Try
            For hop = 1 To 6
                Using r = Await _plain.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(False)
                    If CInt(r.StatusCode) >= 300 AndAlso CInt(r.StatusCode) < 400 AndAlso r.Headers.Location IsNot Nothing Then
                        u = New Uri(u, r.Headers.Location)
                        If u.Scheme <> "https" AndAlso u.Scheme <> "http" Then Return Nothing
                        Dim p = Coords.FromUrl(u.ToString())
                        If p IsNot Nothing Then Return p
                    Else
                        ' some pages only have the place inside
                        Dim buf(400000) As Byte, n = 0
                        Using s = Await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(False)
                            Do While n < buf.Length
                                Dim k = Await s.ReadAsync(buf.AsMemory(n), ct).ConfigureAwait(False)
                                If k = 0 Then Exit Do
                                n += k
                            Loop
                        End Using
                        Dim body = Text.Encoding.UTF8.GetString(buf, 0, n)
                        Dim m = Regex.Match(body, "center=(-?\d+\.\d+)(?:%2C|,)(-?\d+\.\d+)")
                        If Not m.Success Then m = Regex.Match(body, "!3d(-?\d+\.\d+)!4d(-?\d+\.\d+)")
                        If Not m.Success Then Return Nothing
                        Dim lat = Double.Parse(m.Groups(1).Value, Inv), lon = Double.Parse(m.Groups(2).Value, Inv)
                        Return If(GeoPoint.Valid(lat, lon), New GeoPoint(lat, lon), Nothing)
                    End If
                End Using
            Next
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is IOException
        End Try
        Return Nothing
    End Function
End Module

Public Class MapStyle
    Public Property Id As String
    Public Property Url As String
    Public Property Credit As String
    Public Property MaxZoom As Integer

    Public Shared ReadOnly All As MapStyle() = {
        New MapStyle With {.Id = "street", .Url = "https://tile.openstreetmap.org/{z}/{x}/{y}.png", .Credit = "© OpenStreetMap contributors", .MaxZoom = 19},
        New MapStyle With {.Id = "satellite", .Url = "https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}", .Credit = "Imagery © Esri, Maxar, Earthstar Geographics", .MaxZoom = 19},
        New MapStyle With {.Id = "topo", .Url = "https://a.tile.opentopomap.org/{z}/{x}/{y}.png", .Credit = "© OpenStreetMap contributors, SRTM · © OpenTopoMap (CC-BY-SA)", .MaxZoom = 17}}

    Public Shared Function ById(id As String) As MapStyle
        Return If(All.FirstOrDefault(Function(s) s.Id = id), All(0))
    End Function
End Class

''' <summary>Map pictures, kept on disk so the same place is not downloaded again.</summary>
Public Module TileStore
    Private ReadOnly _slots As New SemaphoreSlim(4)
    Private Const KeepDays As Integer = 30
    Private Const MaxMb As Integer = 300

    Private Function FileOf(s As MapStyle, z As Integer, x As Integer, y As Integer) As String
        Return Path.Combine(Paths.TileCache, s.Id, z.ToString(Inv), x.ToString(Inv), y.ToString(Inv) & ".tile")
    End Function

    Private ReadOnly Inv As CultureInfo = CultureInfo.InvariantCulture

    ''' <summary>The picture file of a tile, or Nothing without internet.</summary>
    Public Async Function GetAsync(s As MapStyle, z As Integer, x As Integer, y As Integer, stillWanted As Func(Of Boolean)) As Task(Of Byte())
        Dim f = FileOf(s, z, x, y), old As Byte() = Nothing
        Try
            If File.Exists(f) Then
                old = Await File.ReadAllBytesAsync(f).ConfigureAwait(False)
                If old.Length > 0 AndAlso File.GetLastWriteTimeUtc(f) > DateTime.UtcNow.AddDays(-KeepDays) Then Return old
            End If
        Catch ex As IOException
        End Try
        Await _slots.WaitAsync().ConfigureAwait(False)
        Try
            If Not stillWanted() Then Return old
            Dim url = s.Url.Replace("{z}", z.ToString(Inv)).Replace("{x}", x.ToString(Inv)).Replace("{y}", y.ToString(Inv))
            Dim data = Await Geo.GetBytesAsync(url, CancellationToken.None).ConfigureAwait(False)
            Try
                Directory.CreateDirectory(Path.GetDirectoryName(f))
                Await File.WriteAllBytesAsync(f, data).ConfigureAwait(False)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            End Try
            Return data
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException
            Return old
        Finally
            _slots.Release()
        End Try
    End Function

    ''' <summary>Deletes the oldest map pictures when there are too many.</summary>
    Public Sub Trim()
        Try
            Dim all = New DirectoryInfo(Paths.TileCache).EnumerateFiles("*.tile", SearchOption.AllDirectories).OrderBy(Function(f) f.LastWriteTimeUtc).ToList()
            Dim total = all.Sum(Function(f) f.Length)
            For Each f In all
                If total <= MaxMb * 1024L * 1024L Then Exit For
                total -= f.Length
                f.Delete()
            Next
        Catch ex As Exception
            Log.Write("Could not tidy the map cache", ex)
        End Try
    End Sub
End Module
