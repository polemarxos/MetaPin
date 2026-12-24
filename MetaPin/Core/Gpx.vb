Imports System.Globalization
Imports System.IO
Imports System.Xml

''' <summary>GPX tracks, and finding where a photo was taken from the time it was taken.</summary>
Public Class GpxTrack
    Public Structure Pt
        Public Time As DateTime      ' UTC
        Public Lat As Double
        Public Lon As Double
        Public Ele As Double?
    End Structure

    Public ReadOnly Property Points As List(Of Pt)
    Public ReadOnly Property Name As String

    Private Sub New(points As List(Of Pt), name As String)
        Me.Points = points
        Me.Name = name
    End Sub

    Public Shared Function Load(file As String) As GpxTrack
        Using s = IO.File.OpenRead(file)
            Return Parse(s)
        End Using
    End Function

    Public Shared Function Parse(input As Stream) As GpxTrack
        Dim pts As New List(Of Pt), name = ""
        Using r = XmlReader.Create(input, New XmlReaderSettings With {.DtdProcessing = DtdProcessing.Ignore, .XmlResolver = Nothing})
            Dim inPt = False, cur As New Pt, hasTime = False, field = ""
            Dim finish = Sub()
                             If hasTime AndAlso GeoPoint.Valid(cur.Lat, cur.Lon) Then pts.Add(cur)
                             inPt = False
                         End Sub
            Do While r.Read()
                Select Case r.NodeType
                    Case XmlNodeType.Element
                        field = r.LocalName
                        If field = "trkpt" OrElse field = "rtept" OrElse field = "wpt" Then
                            inPt = True
                            hasTime = False
                            cur = New Pt With {.Lat = Num(r.GetAttribute("lat")), .Lon = Num(r.GetAttribute("lon"))}
                            If r.IsEmptyElement Then finish()
                        End If
                    Case XmlNodeType.Text, XmlNodeType.CDATA
                        Dim t = r.Value.Trim()
                        If inPt AndAlso field = "ele" Then
                            Dim v = Num(t)
                            If Not Double.IsNaN(v) Then cur.Ele = v
                        ElseIf inPt AndAlso field = "time" Then
                            Dim d As DateTime
                            If DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal Or DateTimeStyles.AssumeUniversal, d) Then cur.Time = d : hasTime = True
                        ElseIf Not inPt AndAlso field = "name" AndAlso name = "" Then
                            name = t
                        End If
                    Case XmlNodeType.EndElement
                        If r.LocalName = "trkpt" OrElse r.LocalName = "rtept" OrElse r.LocalName = "wpt" Then finish()
                        field = ""
                End Select
            Loop
        End Using
        Return New GpxTrack(pts.OrderBy(Function(p) p.Time).ToList(), name)
    End Function

    Private Shared Function Num(s As String) As Double
        Dim v As Double
        Return If(Double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, v), v, Double.NaN)
    End Function

    ''' <summary>
    ''' Where the track was at a time (UTC): between two points it is interpolated when they are at most maxGapSeconds apart;
    ''' before the start, after the end or inside a longer gap the nearest point is used if it is that close.
    ''' </summary>
    Public Function Locate(t As DateTime, maxGapSeconds As Double) As GeoPoint
        If Points.Count = 0 Then Return Nothing
        Dim near = Function(p As Pt) If(Math.Abs((p.Time - t).TotalSeconds) <= maxGapSeconds, New GeoPoint(p.Lat, p.Lon, p.Ele), Nothing)
        Dim lo = 0, hi = Points.Count - 1
        If t <= Points(0).Time Then Return near(Points(0))
        If t >= Points(hi).Time Then Return near(Points(hi))
        Do While hi - lo > 1
            Dim mid = (lo + hi) \ 2
            If Points(mid).Time <= t Then lo = mid Else hi = mid
        Loop
        Dim a = Points(lo), b = Points(hi)
        Dim span = (b.Time - a.Time).TotalSeconds
        If span > maxGapSeconds Then Return near(If(t - a.Time <= b.Time - t, a, b))
        Dim f = If(span = 0, 0, (t - a.Time).TotalSeconds / span)
        Dim ele = If(a.Ele.HasValue AndAlso b.Ele.HasValue, a.Ele.Value + (b.Ele.Value - a.Ele.Value) * f, If(a.Ele, b.Ele))
        Dim dLon = b.Lon - a.Lon
        If dLon > 180 Then dLon -= 360
        If dLon < -180 Then dLon += 360
        Dim lon = a.Lon + dLon * f
        If lon > 180 Then lon -= 360
        If lon < -180 Then lon += 360
        Return New GeoPoint(a.Lat + (b.Lat - a.Lat) * f, lon, ele)
    End Function
End Class
