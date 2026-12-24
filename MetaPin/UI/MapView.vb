Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms

Public Class PointEventArgs
    Inherits EventArgs
    Public Property Point As GeoPoint
    Public Property Files As String()
End Class

Public Class MarkerEventArgs
    Inherits EventArgs
    Public Property Files As List(Of MediaFile)
    Public Property Add As Boolean
End Class

''' <summary>A map that can be dragged and zoomed. Shows the photos where they were taken, and the orange pin of the new location.</summary>
Public Class MapView
    Inherits Control

    Private Class Cluster
        Public X As Double, Y As Double           ' 0..1 on the world map
        Public Files As New List(Of MediaFile)
        Public Bounds As Rectangle
    End Class

    Private _style As MapStyle = MapStyle.All(0)
    Private _x As Double = 0.5, _y As Double = 0.4, _zoom As Integer = 3
    Private ReadOnly _tiles As New Dictionary(Of (Integer, Integer, Integer), Bitmap)
    Private ReadOnly _order As New LinkedList(Of (Integer, Integer, Integer))
    Private ReadOnly _asked As New HashSet(Of (Integer, Integer, Integer))
    Private ReadOnly _failed As New Dictionary(Of (Integer, Integer, Integer), DateTime)
    Private _generation As Integer
    Private _files As New List(Of MediaFile)
    Private _selected As New HashSet(Of MediaFile)
    Private _clusters As List(Of Cluster)
    Private _pin As GeoPoint
    Private _hoverDrop As Point?
    Private _downAt As Point?, _dragPin As Boolean, _moved As Boolean, _startX As Double, _startY As Double, _pinGrab As Size
    Private _hot As Integer = -1

    Public Property Thumbs As ThumbStore
    Public Property Track As GpxTrack
    ''' <summary>The user may place and move the pin.</summary>
    Public Property CanPin As Boolean = True

    Public Event PinPlaced As EventHandler(Of PointEventArgs)
    Public Event MarkerClicked As EventHandler(Of MarkerEventArgs)
    Public Event FilesDropped As EventHandler(Of PointEventArgs)
    Public Event MenuWanted As EventHandler(Of PointEventArgs)
    Public Event ViewChanged As EventHandler

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        AllowDrop = True
        TabStop = False
        BackColor = Theme.Back
    End Sub

    ' ---------- world and screen ----------

    Private ReadOnly Property TileSize As Integer
        Get
            Return Dip(256)
        End Get
    End Property

    Private ReadOnly Property World As Double
        Get
            Return TileSize * Math.Pow(2, _zoom)
        End Get
    End Property

    Private Shared Function LonX(lon As Double) As Double
        Return (lon + 180) / 360
    End Function

    Private Shared Function LatY(lat As Double) As Double
        Dim s = Math.Sin(Math.Clamp(lat, -85.05112, 85.05112) * Math.PI / 180)
        Return 0.5 - Math.Log((1 + s) / (1 - s)) / (4 * Math.PI)
    End Function

    Private Function ToScreen(x As Double, y As Double) As PointF
        Dim dx = x - _x
        dx -= Math.Round(dx)          ' the nearest copy of the world
        Return New PointF(CSng(Width / 2 + dx * World), CSng(Height / 2 + (y - _y) * World))
    End Function

    Private Function ToScreen(p As GeoPoint) As PointF
        Return ToScreen(LonX(p.Lon), LatY(p.Lat))
    End Function

    Public Function FromScreen(p As Point) As GeoPoint
        Dim x = _x + (p.X - Width / 2) / World, y = Math.Clamp(_y + (p.Y - Height / 2) / World, 0, 1)
        x -= Math.Floor(x)
        Dim lat = Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y))) * 180 / Math.PI
        Return New GeoPoint(Math.Round(Math.Clamp(lat, -90, 90), 6), Math.Round(Math.Clamp(x * 360 - 180, -180, 180), 6))
    End Function

    Public ReadOnly Property Center As GeoPoint
        Get
            Return FromScreen(New Point(Width \ 2, Height \ 2))
        End Get
    End Property

    Public ReadOnly Property Zoom As Integer
        Get
            Return _zoom
        End Get
    End Property

    Public Sub Go(p As GeoPoint, zoom As Integer)
        _x = LonX(p.Lon)
        _y = LatY(p.Lat)
        If zoom <> _zoom Then _clusters = Nothing
        _zoom = Math.Clamp(zoom, 2, _style.MaxZoom)
        Settle()
    End Sub

    ''' <summary>Moves only if the place is not on screen already.</summary>
    Public Sub Reveal(p As GeoPoint, Optional minZoom As Integer = 0)
        Dim s = ToScreen(p)
        Dim inside = Rectangle.Inflate(ClientRectangle, -Dip(60), -Dip(60)).Contains(Point.Round(s))
        If Not inside OrElse _zoom < minZoom Then Go(p, Math.Max(_zoom, minZoom)) Else Invalidate()
    End Sub

    ''' <summary>Shows all these places at once.</summary>
    Public Sub Fit(points As IEnumerable(Of GeoPoint))
        Dim l = points.ToList()
        If l.Count = 0 OrElse Width < 50 OrElse Height < 50 Then Return
        ' east-west: start after the largest empty gap, so places on both sides of the date line stay together
        Dim xs = l.Select(Function(p) LonX(p.Lon)).OrderBy(Function(v) v).ToList()
        Dim gap = xs(0) + 1 - xs(xs.Count - 1), start = xs(0)
        For i = 1 To xs.Count - 1
            If xs(i) - xs(i - 1) > gap Then gap = xs(i) - xs(i - 1) : start = xs(i)
        Next
        Dim w = 1 - gap
        Dim top = l.Min(Function(p) LatY(p.Lat)), bottom = l.Max(Function(p) LatY(p.Lat))
        _x = start + w / 2
        _x -= Math.Floor(_x)
        _y = (top + bottom) / 2
        Dim z = 16
        Do While z > 2 AndAlso (w * Dip(256) * Math.Pow(2, z) > Width - Dip(120) OrElse (bottom - top) * Dip(256) * Math.Pow(2, z) > Height - Dip(140)) : z -= 1 : Loop
        _zoom = Math.Min(z, _style.MaxZoom)
        _clusters = Nothing
        Settle()
    End Sub

    Private Sub Settle()
        _x -= Math.Floor(_x)
        Dim half = Math.Min(0.5, Height / 2 / World)
        _y = Math.Clamp(_y, half, 1 - half)
        If _failed.Count > 0 Then _failed.Clear()
        Invalidate()
        RaiseEvent ViewChanged(Me, EventArgs.Empty)
    End Sub

    Public Sub ZoomBy(steps As Integer, Optional at As Point? = Nothing)
        Dim z = Math.Clamp(_zoom + steps, 2, _style.MaxZoom)
        If z = _zoom Then Return
        Dim c = If(at, New Point(Width \ 2, Height \ 2))
        Dim wx = _x + (c.X - Width / 2) / World, wy = _y + (c.Y - Height / 2) / World
        _zoom = z
        _x = wx - (c.X - Width / 2) / World
        _y = wy - (c.Y - Height / 2) / World
        _clusters = Nothing
        Settle()
    End Sub

    Public Sub UseStyle(id As String)
        _style = MapStyle.ById(id)
        _generation += 1
        For Each b In _tiles.Values : b.Dispose() : Next
        _tiles.Clear() : _order.Clear() : _asked.Clear() : _failed.Clear()
        If _zoom > _style.MaxZoom Then _zoom = _style.MaxZoom : _clusters = Nothing
        Settle()
    End Sub

    ' ---------- content ----------

    Public Sub SetFiles(files As IEnumerable(Of MediaFile))
        _files = files.Where(Function(f) f.Point IsNot Nothing).ToList()
        _clusters = Nothing
        Invalidate()
    End Sub

    Public Sub SetSelected(files As IEnumerable(Of MediaFile))
        _selected = files.ToHashSet()
        Invalidate()
    End Sub

    Public Property Pin As GeoPoint
        Get
            Return _pin
        End Get
        Set(value As GeoPoint)
            _pin = value
            Invalidate()
        End Set
    End Property

    ''' <summary>Photos closer than a marker's width are shown as one marker with a number.</summary>
    Private Function Clusters() As List(Of Cluster)
        If _clusters IsNot Nothing Then Return _clusters
        Dim list As New List(Of Cluster), cell = Dip(56) / World
        Dim grid As New Dictionary(Of (Long, Long), List(Of Cluster))
        For Each f In _files
            Dim x = LonX(f.Point.Lon), y = LatY(f.Point.Lat)
            Dim gx = CLng(Math.Floor(x / cell)), gy = CLng(Math.Floor(y / cell)), found As Cluster = Nothing
            For i = gx - 1 To gx + 1
                For j = gy - 1 To gy + 1
                    Dim near As List(Of Cluster) = Nothing
                    If Not grid.TryGetValue((i, j), near) Then Continue For
                    found = near.FirstOrDefault(Function(c) Math.Abs(c.X - x) < cell AndAlso Math.Abs(c.Y - y) < cell)
                    If found IsNot Nothing Then Exit For
                Next
                If found IsNot Nothing Then Exit For
            Next
            If found Is Nothing Then
                found = New Cluster With {.X = x, .Y = y}
                list.Add(found)
                Dim here As List(Of Cluster) = Nothing
                If Not grid.TryGetValue((gx, gy), here) Then here = New List(Of Cluster) : grid((gx, gy)) = here
                here.Add(found)
            End If
            found.Files.Add(f)
        Next
        _clusters = list
        Return list
    End Function

    ' ---------- painting ----------

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(If(Theme.Dark, Color.FromArgb(38, 44, 56), Color.FromArgb(221, 226, 232)))
        If Width < 10 OrElse Height < 10 Then Return
        PaintTiles(g)
        g.SmoothingMode = SmoothingMode.AntiAlias
        If Track IsNot Nothing Then PaintTrack(g)
        PaintMarkers(g)
        If _hoverDrop.HasValue Then
            DrawPin(g, _hoverDrop.Value, Dip(44), 255)
        ElseIf _pin IsNot Nothing Then
            DrawPin(g, Point.Round(ToScreen(_pin)), Dip(44), 255)
        End If
        PaintButtons(g)
        ' the map's owners must be named on it
        Dim font = Theme.F(8), w = TextWidth(_style.Credit, font) + Dip(12)
        Dim r = New Rectangle(Math.Max(0, Width - w), Height - Dip(18), w, Dip(18))
        Using b As New SolidBrush(Color.FromArgb(205, If(Theme.Dark, Color.Black, Color.White)))
            g.FillRectangle(b, r)
        End Using
        ' GDI text can't be drawn on a see-through background cleanly, GDI+ can
        Using b As New SolidBrush(If(Theme.Dark, Color.FromArgb(220, 225, 235), Color.FromArgb(50, 60, 75))), f As New StringFormat With {.LineAlignment = StringAlignment.Center, .Alignment = StringAlignment.Center, .FormatFlags = StringFormatFlags.NoWrap}
            g.DrawString(_style.Credit, font, b, New RectangleF(r.X - Dip(4), r.Y, r.Width + Dip(8), r.Height), f)
        End Using
    End Sub

    Private Sub PaintTiles(g As Graphics)
        Dim n = 1 << _zoom, ts = TileSize
        Dim left = _x * World - Width / 2, top = _y * World - Height / 2
        g.InterpolationMode = If(ts = 256, InterpolationMode.NearestNeighbor, InterpolationMode.HighQualityBilinear)
        g.PixelOffsetMode = PixelOffsetMode.Half
        Dim wanted As New List(Of (Double, Integer, Integer, Integer))
        For ty = CInt(Math.Floor(top / ts)) To CInt(Math.Floor((top + Height) / ts))
            If ty < 0 OrElse ty >= n Then Continue For
            For tx = CInt(Math.Floor(left / ts)) To CInt(Math.Floor((left + Width) / ts))
                Dim x = ((tx Mod n) + n) Mod n
                Dim r = New Rectangle(CInt(Math.Floor(tx * CDbl(ts) - left)), CInt(Math.Floor(ty * CDbl(ts) - top)), ts, ts)
                Dim b As Bitmap = Nothing
                If _tiles.TryGetValue((_zoom, x, ty), b) Then
                    _order.Remove((_zoom, x, ty)) : _order.AddLast((_zoom, x, ty))
                    g.DrawImage(b, r)
                Else
                    ' part of a coarser picture until the right one arrives
                    For up = 1 To Math.Min(5, _zoom)
                        If _tiles.TryGetValue((_zoom - up, x >> up, ty >> up), b) Then
                            Dim part = b.Width / CSng(1 << up)
                            Dim im = g.InterpolationMode
                            g.InterpolationMode = InterpolationMode.Bilinear
                            Dim src As New RectangleF((x And ((1 << up) - 1)) * part, (ty And ((1 << up) - 1)) * part, part, part)
                            Using att As New Imaging.ImageAttributes
                                att.SetWrapMode(WrapMode.TileFlipXY)
                                g.DrawImage(b, r, src.X, src.Y, src.Width, src.Height, GraphicsUnit.Pixel, att)
                            End Using
                            g.InterpolationMode = im
                            Exit For
                        End If
                    Next
                    wanted.Add((Math.Abs(r.X + ts / 2 - Width / 2) + Math.Abs(r.Y + ts / 2 - Height / 2), _zoom, x, ty))
                End If
            Next
        Next
        For Each t In wanted.OrderBy(Function(k) k.Item1) : Ask((t.Item2, t.Item3, t.Item4)) : Next
        g.PixelOffsetMode = PixelOffsetMode.Default
    End Sub

    Private Async Sub Ask(key As (Z As Integer, X As Integer, Y As Integer))
        If _asked.Contains(key) Then Return
        Dim until As DateTime
        If _failed.TryGetValue(key, until) AndAlso until > DateTime.UtcNow Then Return
        _asked.Add(key)
        Dim gen = _generation, b As Bitmap = Nothing
        Try
            Dim data = Await TileStore.GetAsync(_style, key.Z, key.X, key.Y, Function() gen = _generation AndAlso Math.Abs(key.Z - _zoom) <= 1 AndAlso Not IsDisposed)
            If data IsNot Nothing Then
                Using ms As New MemoryStream(data), src = Image.FromStream(ms)
                    b = New Bitmap(src.Width, src.Height, Imaging.PixelFormat.Format32bppPArgb)
                    Using g = Graphics.FromImage(b)
                        g.DrawImage(src, New Rectangle(0, 0, b.Width, b.Height))
                    End Using
                End Using
            End If
        Catch ex As Exception
            Log.Write("Map picture", ex)
        End Try
        If gen <> _generation OrElse IsDisposed Then
            b?.Dispose()
            Return
        End If
        _asked.Remove(key)
        If b Is Nothing Then
            _failed(key) = DateTime.UtcNow.AddSeconds(20)
            Return
        End If
        _tiles(key) = b
        _order.AddLast(key)
        Do While _order.Count > 260
            Dim old = _order.First.Value
            _order.RemoveFirst()
            _tiles(old).Dispose()
            _tiles.Remove(old)
        Loop
        Invalidate()
    End Sub

    Private Sub PaintTrack(g As Graphics)
        Dim pts As New List(Of PointF), last As New PointF(-99999, 0)
        Using halo As New Pen(Color.FromArgb(200, Color.White), Dip(6)) With {.LineJoin = LineJoin.Round, .StartCap = LineCap.Round, .EndCap = LineCap.Round}, pen As New Pen(Color.FromArgb(220, 38, 38), Dip(3)) With {.LineJoin = LineJoin.Round, .StartCap = LineCap.Round, .EndCap = LineCap.Round}
            For Each t In Track.Points
                Dim s = ToScreen(LonX(t.Lon), LatY(t.Lat))
                ' far away points would overflow the drawing library
                s = New PointF(Math.Clamp(s.X, -20000, 20000), Math.Clamp(s.Y, -20000, 20000))
                If Math.Abs(s.X - last.X) + Math.Abs(s.Y - last.Y) < 2 Then Continue For
                pts.Add(s)
                last = s
            Next
            If pts.Count < 2 Then Return
            g.DrawLines(halo, pts.ToArray())
            g.DrawLines(pen, pts.ToArray())
        End Using
    End Sub

    Private Sub PaintMarkers(g As Graphics)
        Dim size = Dip(44)
        ' selected ones on top
        For Each c In Clusters().OrderBy(Function(k) k.Files.Any(Function(f) _selected.Contains(f)))
            Dim s = ToScreen(c.X, c.Y)
            Dim r = New Rectangle(CInt(s.X) - size \ 2, CInt(s.Y) - size - Dip(8), size, size)
            c.Bounds = If(r.IntersectsWith(ClientRectangle) AndAlso Math.Abs(s.X) < 30000 AndAlso Math.Abs(s.Y) < 30000, New Rectangle(r.X, r.Y, size, size + Dip(8)), Rectangle.Empty)
            If c.Bounds.IsEmpty Then Continue For
            Dim sel = c.Files.Any(Function(f) _selected.Contains(f))
            Dim edge = If(sel, Theme.Accent, Color.White)
            Using shade As New SolidBrush(Color.FromArgb(60, Color.Black)), b As New SolidBrush(edge)
                g.FillEllipse(shade, s.X - Dip(6), s.Y - Dip(2), Dip(12), Dip(5))
                g.FillPolygon(b, {New PointF(s.X - Dip(7), r.Bottom - Dip(2)), New PointF(s.X + Dip(7), r.Bottom - Dip(2)), New PointF(s.X, s.Y)})
            End Using
            Theme.Fill(g, Rectangle.Inflate(r, 1, 1), Dip(9), Color.FromArgb(255, If(Theme.Dark, 70, 175), If(Theme.Dark, 78, 182), If(Theme.Dark, 92, 194)))
            Theme.Fill(g, r, Dip(8), edge)
            Dim inner = Rectangle.Inflate(r, -Dip(3), -Dip(3))
            Dim first = If(c.Files.FirstOrDefault(Function(f) _selected.Contains(f)), c.Files(0))
            Dim t = Thumbs?.Get(first)
            If t IsNot Nothing Then
                Dim state = g.Save()
                Using clip = Theme.Round(inner, Dip(6))
                    g.SetClip(clip, CombineMode.Intersect)
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear
                    Dim cut = Math.Min(t.Width, t.Height)
                    g.DrawImage(t, inner, New Rectangle((t.Width - cut) \ 2, (t.Height - cut) \ 2, cut, cut), GraphicsUnit.Pixel)
                End Using
                g.Restore(state)
            Else
                Theme.Fill(g, inner, Dip(6), Theme.Raised)
                Icons.Draw(g, If(first.IsVideo, "video", "photo"), Rectangle.Inflate(inner, -Dip(8), -Dip(8)), Theme.Dim_)
            End If
            If c.Files.Count > 1 Then
                Dim n = If(c.Files.Count > 999, "999+", c.Files.Count.ToString()), f = Theme.F(8, True)
                Dim w = Math.Max(Dip(20), TextWidth(n, f) + Dip(10))
                Dim br = New Rectangle(r.Right - w + Dip(8), r.Y - Dip(8), w, Dip(20))
                Theme.Fill(g, br, Dip(10), If(sel, Theme.Accent, Color.FromArgb(79, 70, 229)))
                Theme.Text(g, n, f, br, Color.White, CenterText)
            End If
        Next
    End Sub

    ''' <summary>The orange pin; its tip is at the given point.</summary>
    Public Shared Sub DrawPin(g As Graphics, tip As Point, h As Integer, alpha As Integer)
        If Math.Abs(tip.X) > 30000 OrElse Math.Abs(tip.Y) > 30000 Then Return
        Dim state = g.Save()
        g.SmoothingMode = SmoothingMode.AntiAlias
        g.TranslateTransform(tip.X, tip.Y)
        g.ScaleTransform(h / 404.0F, h / 404.0F)
        g.TranslateTransform(-256, -460)
        Using shade As New SolidBrush(Color.FromArgb(70, Color.Black)), p As New GraphicsPath, pen As New Pen(Color.FromArgb(alpha, Color.White), 34) With {.LineJoin = LineJoin.Round}
            g.FillEllipse(shade, 186, 440, 140, 40)
            p.AddBezier(256, 56, 170, 56, 104, 122, 104, 206)
            p.AddBezier(104, 206, 104, 300, 214, 404, 244, 452)
            p.AddBezier(244, 452, 250, 462, 262, 462, 268, 452)
            p.AddBezier(268, 452, 298, 404, 408, 300, 408, 206)
            p.AddBezier(408, 206, 408, 122, 342, 56, 256, 56)
            p.CloseFigure()
            g.DrawPath(pen, p)
            Using b As New LinearGradientBrush(New PointF(0, 50), New PointF(0, 470), Color.FromArgb(alpha, 253, 150, 80), Color.FromArgb(alpha, 249, 115, 22))
                g.FillPath(b, p)
            End Using
            g.FillEllipse(Brushes.White, 198, 148, 116, 116)
        End Using
        g.Restore(state)
    End Sub

    Private Function ButtonRect(i As Integer) As Rectangle
        Return New Rectangle(Width - Dip(48), Dip(12) + i * Dip(40), Dip(36), Dip(36))
    End Function

    Private Sub PaintButtons(g As Graphics)
        For i = 0 To 2
            Dim r = ButtonRect(i)
            Theme.Fill(g, r, Dip(8), If(i = _hot, Theme.Hover, Theme.Panel))
            Theme.Border(g, r, Dip(8), Theme.Line)
            Dim on_ = If(i = 0, _zoom < _style.MaxZoom, If(i = 1, _zoom > 2, _files.Count > 0))
            Icons.Draw(g, {"plus", "minus", "fit"}(i), Rectangle.Inflate(r, -Dip(9), -Dip(9)), If(on_, Theme.Ink, Theme.Mix(Theme.Dim_, Theme.Panel, 0.55)))
        Next
    End Sub

    ' ---------- mouse ----------

    Private Function PinRect() As Rectangle
        If _pin Is Nothing Then Return Rectangle.Empty
        Dim s = Point.Round(ToScreen(_pin))
        Return New Rectangle(s.X - Dip(18), s.Y - Dip(46), Dip(36), Dip(48))
    End Function

    Private Function ClusterAt(p As Point) As Cluster
        Return Clusters().Where(Function(c) c.Bounds.Contains(p)).OrderByDescending(Function(c) c.Files.Any(Function(f) _selected.Contains(f))).FirstOrDefault()
    End Function

    Private Function ButtonAt(p As Point) As Integer
        For i = 0 To 2
            If ButtonRect(i).Contains(p) Then Return i
        Next
        Return -1
    End Function

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        Focus()
        If e.Button = MouseButtons.Left AndAlso ButtonAt(e.Location) < 0 Then
            _downAt = e.Location
            _moved = False
            _dragPin = CanPin AndAlso PinRect().Contains(e.Location)
            _startX = _x : _startY = _y
            If _dragPin Then
                Dim s = Point.Round(ToScreen(_pin))
                _pinGrab = New Size(s.X - e.X, s.Y - e.Y)
            End If
        End If
        MyBase.OnMouseDown(e)
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        If _downAt.HasValue Then
            Dim d = _downAt.Value
            If Not _moved AndAlso (Math.Abs(e.X - d.X) > Dip(4) OrElse Math.Abs(e.Y - d.Y) > Dip(4)) Then _moved = True
            If _moved Then
                If _dragPin Then
                    _pin = FromScreen(e.Location + _pinGrab)
                    Invalidate()
                Else
                    Cursor = Cursors.SizeAll
                    _x = _startX - (e.X - d.X) / World
                    _y = _startY - (e.Y - d.Y) / World
                    Settle()
                End If
            End If
        Else
            Dim h = ButtonAt(e.Location)
            If h <> _hot Then _hot = h : Invalidate()
            Cursor = If(h >= 0 OrElse PinRect().Contains(e.Location) OrElse ClusterAt(e.Location) IsNot Nothing, Cursors.Hand, If(CanPin, Cursors.Cross, Cursors.Default))
        End If
        MyBase.OnMouseMove(e)
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        If _hot >= 0 Then _hot = -1 : Invalidate()
        MyBase.OnMouseLeave(e)
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        If e.Button = MouseButtons.Left Then
            Dim wasDown = _downAt.HasValue, pin = _dragPin
            _downAt = Nothing
            _dragPin = False
            If wasDown AndAlso _moved AndAlso pin Then
                RaiseEvent PinPlaced(Me, New PointEventArgs With {.Point = _pin})
            ElseIf wasDown AndAlso Not _moved AndAlso Not pin AndAlso e.Clicks <= 1 Then
                Dim c = ClusterAt(e.Location)
                If c IsNot Nothing Then
                    RaiseEvent MarkerClicked(Me, New MarkerEventArgs With {.Files = c.Files.ToList(), .Add = (ModifierKeys And Keys.Control) <> 0})
                ElseIf CanPin Then
                    _pin = FromScreen(e.Location)
                    Invalidate()
                    RaiseEvent PinPlaced(Me, New PointEventArgs With {.Point = _pin})
                End If
            End If
        ElseIf e.Button = MouseButtons.Right Then
            RaiseEvent MenuWanted(Me, New PointEventArgs With {.Point = FromScreen(e.Location)})
        End If
        MyBase.OnMouseUp(e)
    End Sub

    Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
        If e.Button = MouseButtons.Left Then
            Select Case ButtonAt(e.Location)
                Case 0 : ZoomBy(1)
                Case 1 : ZoomBy(-1)
                Case 2 : Fit(_files.Select(Function(f) f.Point))
            End Select
        End If
        MyBase.OnMouseClick(e)
    End Sub

    Protected Overrides Sub OnMouseDoubleClick(e As MouseEventArgs)
        If e.Button = MouseButtons.Left AndAlso ButtonAt(e.Location) < 0 AndAlso ClusterAt(e.Location) Is Nothing Then
            ZoomBy(1, e.Location)
        ElseIf e.Button = MouseButtons.Left AndAlso ButtonAt(e.Location) >= 0 Then
            OnMouseClick(e)
        End If
        MyBase.OnMouseDoubleClick(e)
    End Sub

    Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
        If Not _downAt.HasValue Then ZoomBy(Math.Sign(e.Delta), e.Location)
        MyBase.OnMouseWheel(e)
    End Sub

    ' ---------- drop photos on the map ----------

    Private Shared Function HasMedia(e As DragEventArgs) As Boolean
        Dim f = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
        Return f IsNot Nothing AndAlso f.Any(Function(x) MediaFormat.ForFile(x) IsNot Nothing OrElse Directory.Exists(x))
    End Function

    Protected Overrides Sub OnDragEnter(e As DragEventArgs)
        If CanPin AndAlso HasMedia(e) Then e.Effect = DragDropEffects.Copy
        MyBase.OnDragEnter(e)
    End Sub

    Protected Overrides Sub OnDragOver(e As DragEventArgs)
        If CanPin AndAlso (_hoverDrop.HasValue OrElse HasMedia(e)) Then
            e.Effect = DragDropEffects.Copy
            _hoverDrop = PointToClient(New Point(e.X, e.Y))
            Invalidate()
        End If
        MyBase.OnDragOver(e)
    End Sub

    Protected Overrides Sub OnDragLeave(e As EventArgs)
        _hoverDrop = Nothing
        Invalidate()
        MyBase.OnDragLeave(e)
    End Sub

    Protected Overrides Sub OnDragDrop(e As DragEventArgs)
        Dim at = PointToClient(New Point(e.X, e.Y))
        _hoverDrop = Nothing
        Invalidate()
        Dim files = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
        If CanPin AndAlso files IsNot Nothing Then RaiseEvent FilesDropped(Me, New PointEventArgs With {.Point = FromScreen(at), .Files = files})
        MyBase.OnDragDrop(e)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            _generation += 1
            For Each b In _tiles.Values : b.Dispose() : Next
            _tiles.Clear()
        End If
        MyBase.Dispose(disposing)
    End Sub
End Class
