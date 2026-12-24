Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms

''' <summary>The opened files as small pictures. Files can be dragged from here onto the map.</summary>
Public Class FileGrid
    Inherits Control

    Private ReadOnly _bar As New VScrollBar
    Private _items As New List(Of MediaFile)
    Private ReadOnly _selected As New HashSet(Of MediaFile)
    Private _anchor As Integer = -1, _focus As Integer = -1, _hot As Integer = -1
    Private _downAt As Point?, _downItem As Integer = -1, _pendingSingle As Boolean
    Private _band As Rectangle?, _bandFrom As Point, _bandKeep As HashSet(Of MediaFile)
    Public Property Thumbs As ThumbStore
    Public Property EmptyText As String = ""
    Public Event SelectionChanged As EventHandler
    Public Event ItemOpened As EventHandler
    Public Event RemoveWanted As EventHandler
    Public Event MenuWanted As EventHandler

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        TabStop = True
        BackColor = Theme.Panel
        _bar.Dock = DockStyle.Right
        _bar.Visible = False
        _bar.TabStop = False
        Controls.Add(_bar)
        AddHandler _bar.ValueChanged, Sub() Invalidate()
        AddHandler _bar.HandleCreated, Sub() Theme.Native(_bar)
    End Sub

    Public ReadOnly Property Items As IReadOnlyList(Of MediaFile)
        Get
            Return _items
        End Get
    End Property

    ''' <summary>In the order they are shown.</summary>
    Public Function Selected() As List(Of MediaFile)
        Return _items.Where(Function(f) _selected.Contains(f)).ToList()
    End Function

    Public Sub SetItems(items As List(Of MediaFile))
        _items = items
        Dim n = _selected.RemoveWhere(Function(f) Not items.Contains(f))
        _anchor = -1 : _focus = -1 : _hot = -1
        FixBar()
        Invalidate()
        If n > 0 Then RaiseEvent SelectionChanged(Me, EventArgs.Empty)
    End Sub

    Public Sub SelectFiles(files As IEnumerable(Of MediaFile), Optional reveal As Boolean = True)
        _selected.Clear()
        For Each f In files : _selected.Add(f) : Next
        Dim i = _items.FindIndex(Function(f) _selected.Contains(f))
        _anchor = i : _focus = i
        If reveal AndAlso i >= 0 Then ScrollTo(i)
        Changed()
    End Sub

    Public Sub SelectAll()
        SelectFiles(_items, False)
    End Sub

    Private Sub Changed()
        Invalidate()
        RaiseEvent SelectionChanged(Me, EventArgs.Empty)
    End Sub

    ' ---------- places ----------

    Private ReadOnly Property Area As Integer
        Get
            Return Width - If(_bar.Visible, _bar.Width, 0)
        End Get
    End Property

    Private ReadOnly Property Cols As Integer
        Get
            Return Math.Max(1, (Area - Dip(16)) \ Dip(128))
        End Get
    End Property

    Private ReadOnly Property CellW As Integer
        Get
            Return Math.Max(Dip(60), (Area - Dip(16)) \ Cols)
        End Get
    End Property

    Private ReadOnly Property CellH As Integer
        Get
            Return CellW + Dip(26)
        End Get
    End Property

    Private Function Cell(i As Integer) As Rectangle
        Return New Rectangle(Dip(8) + (i Mod Cols) * CellW, Dip(4) + (i \ Cols) * CellH - _bar.Value, CellW, CellH)
    End Function

    Private Sub FixBar()
        For pass = 1 To 2
            Dim total = ((_items.Count + Cols - 1) \ Cols) * CellH + Dip(8)
            Dim need = total > Height AndAlso Height > 0
            If need Then
                _bar.Maximum = Math.Max(0, total)
                _bar.LargeChange = Math.Max(1, Height)
                _bar.SmallChange = Math.Max(1, CellH \ 3)
                _bar.Value = Math.Clamp(_bar.Value, 0, Math.Max(0, total - Height))
            Else
                _bar.Value = 0
            End If
            If _bar.Visible = need Then Exit For
            _bar.Visible = need
        Next
    End Sub

    Private Sub SetScroll(v As Integer)
        If _bar.Visible Then _bar.Value = Math.Clamp(v, 0, Math.Max(0, _bar.Maximum - _bar.LargeChange + 1))
    End Sub

    Private Sub ScrollTo(i As Integer)
        Dim r = Cell(i)
        If r.Top < 0 Then SetScroll(_bar.Value + r.Top - Dip(4))
        If r.Bottom > Height Then SetScroll(_bar.Value + r.Bottom - Height + Dip(4))
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        FixBar()
    End Sub

    Private Function HitTest(p As Point) As Integer
        If p.X < Dip(8) OrElse p.X >= Dip(8) + Cols * CellW Then Return -1
        Dim row = Math.Floor((p.Y - Dip(4) + _bar.Value) / CellH)
        If row < 0 Then Return -1
        Dim i = CInt(row) * Cols + (p.X - Dip(8)) \ CellW
        If i >= _items.Count Then Return -1
        Return If(Rectangle.Inflate(Cell(i), -Dip(3), -Dip(3)).Contains(p), i, -1)
    End Function

    ' ---------- painting ----------

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        If _items.Count = 0 Then
            TextRenderer.DrawText(g, EmptyText, Theme.F(10), Rectangle.Inflate(ClientRectangle, -Dip(20), -Dip(20)), Theme.Dim_, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix)
            Return
        End If
        Dim first = Math.Max(0, (_bar.Value \ CellH) * Cols)
        For i = first To _items.Count - 1
            Dim r = Cell(i)
            If r.Top > Height Then Exit For
            PaintItem(g, i, Rectangle.Inflate(r, -Dip(3), -Dip(3)))
        Next
        If _band.HasValue Then
            Using b As New SolidBrush(Color.FromArgb(50, Theme.Accent)), p As New Pen(Theme.Accent)
                g.FillRectangle(b, _band.Value)
                g.DrawRectangle(p, _band.Value)
            End Using
        End If
    End Sub

    Private Sub PaintItem(g As Graphics, i As Integer, r As Rectangle)
        Dim f = _items(i), sel = _selected.Contains(f)
        If sel Then
            Theme.Fill(g, r, Dip(8), Theme.AccentSoft)
        ElseIf i = _hot Then
            Theme.Fill(g, r, Dip(8), Theme.Raised)
        End If
        Dim box = New Rectangle(r.X + Dip(5), r.Y + Dip(5), r.Width - Dip(10), r.Width - Dip(10))
        Dim t = Thumbs?.Get(f)
        If t IsNot Nothing Then
            Dim k = Math.Min(box.Width / t.Width, box.Height / t.Height)
            Dim w = Math.Max(1, CInt(t.Width * k)), h = Math.Max(1, CInt(t.Height * k))
            Dim at = New Rectangle(box.X + (box.Width - w) \ 2, box.Y + (box.Height - h) \ 2, w, h)
            Dim state = g.Save()
            Using clip = Theme.Round(at, Dip(5))
                g.SetClip(clip)
                g.InterpolationMode = InterpolationMode.HighQualityBilinear
                g.DrawImage(t, at)
            End Using
            g.Restore(state)
            box = at
        Else
            Theme.Fill(g, box, Dip(6), Theme.Raised)
            Dim s = Dip(34)
            Icons.Draw(g, If(f.IsVideo, "video", "photo"), New Rectangle(box.X + (box.Width - s) \ 2, box.Y + (box.Height - s) \ 2 - Dip(6), s, s), Theme.Dim_)
            Theme.Text(g, f.Format.Name, Theme.F(8), New Rectangle(box.X, box.Y + box.Height \ 2 + Dip(14), box.Width, Dip(16)), Theme.Dim_, CenterText)
        End If
        If f.Point IsNot Nothing Then
            Dim d = Dip(22), c = New Rectangle(box.Right - d - Dip(4), box.Bottom - d - Dip(4), d, d)
            Theme.Fill(g, c, d \ 2, Theme.Pin)
            Icons.Draw(g, "pin", Rectangle.Inflate(c, -Dip(4), -Dip(4)), Color.White)
        End If
        If f.IsVideo AndAlso t IsNot Nothing Then
            Dim txt = If(f.Seconds > 0, Fmt.Duration(f.Seconds), f.Format.Name), fo = Theme.F(8, True)
            Dim c = New Rectangle(box.X + Dip(4), box.Bottom - Dip(22), TextWidth(txt, fo) + Dip(10), Dip(18))
            Theme.Fill(g, c, Dip(5), Color.FromArgb(20, 24, 32))
            Theme.Text(g, txt, fo, c, Color.White, CenterText)
        End If
        If f.ReadError <> "" Then Icons.Draw(g, "warning", New Rectangle(box.X + Dip(4), box.Y + Dip(4), Dip(18), Dip(18)), Theme.Danger)
        Theme.Text(g, f.Name, Theme.F(8.5F), New Rectangle(r.X + Dip(5), r.Bottom - Dip(22), r.Width - Dip(10), Dip(18)), If(sel, Theme.Ink, Theme.Dim_), CenterText)
        If i = _focus AndAlso Focused AndAlso ShowFocusCues Then Theme.Border(g, r, Dip(8), Theme.Accent)
    End Sub

    ' ---------- mouse ----------

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        Focus()
        Dim i = HitTest(e.Location)
        Dim ctrl = (ModifierKeys And Keys.Control) <> 0, shift = (ModifierKeys And Keys.Shift) <> 0
        _downAt = Nothing
        If e.Button = MouseButtons.Right Then
            If i >= 0 AndAlso Not _selected.Contains(_items(i)) Then SelectFiles({_items(i)}, False)
            RaiseEvent MenuWanted(Me, EventArgs.Empty)
        ElseIf e.Button = MouseButtons.Left Then
            _pendingSingle = False
            If i < 0 Then
                _bandKeep = If(ctrl OrElse shift, New HashSet(Of MediaFile)(_selected), New HashSet(Of MediaFile))
                _bandFrom = New Point(e.X, e.Y + _bar.Value)
                _band = New Rectangle(e.X, e.Y, 0, 0)
                If Not ctrl AndAlso Not shift AndAlso _selected.Count > 0 Then _selected.Clear() : Changed()
            Else
                _downAt = e.Location
                _downItem = i
                _focus = i
                If shift AndAlso _anchor >= 0 Then
                    If Not ctrl Then _selected.Clear()
                    For k = Math.Min(_anchor, i) To Math.Max(_anchor, i) : _selected.Add(_items(k)) : Next
                    Changed()
                ElseIf ctrl Then
                    If Not _selected.Remove(_items(i)) Then _selected.Add(_items(i))
                    _anchor = i
                    Changed()
                ElseIf _selected.Contains(_items(i)) Then
                    _pendingSingle = _selected.Count > 1      ' maybe a drag of all of them
                    _anchor = i
                Else
                    _selected.Clear()
                    _selected.Add(_items(i))
                    _anchor = i
                    Changed()
                End If
            End If
        End If
        MyBase.OnMouseDown(e)
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        If _band.HasValue AndAlso e.Button = MouseButtons.Left Then
            If e.Y < 0 Then SetScroll(_bar.Value - Dip(20))
            If e.Y > Height Then SetScroll(_bar.Value + Dip(20))
            Dim fy = _bandFrom.Y - _bar.Value
            Dim b = Rectangle.FromLTRB(Math.Min(_bandFrom.X, e.X), Math.Min(fy, e.Y), Math.Max(_bandFrom.X, e.X), Math.Max(fy, e.Y))
            _band = b
            If b.Width + b.Height > Dip(6) Then
                Dim now = New HashSet(Of MediaFile)(_bandKeep)
                For i = 0 To _items.Count - 1
                    If Rectangle.Inflate(Cell(i), -Dip(8), -Dip(8)).IntersectsWith(b) Then now.Add(_items(i))
                Next
                If Not now.SetEquals(_selected) Then
                    _selected.Clear()
                    _selected.UnionWith(now)
                End If
            End If
            Invalidate()
        ElseIf _downAt.HasValue AndAlso e.Button = MouseButtons.Left Then
            Dim d = SystemInformation.DragSize
            If Math.Abs(e.X - _downAt.Value.X) > d.Width OrElse Math.Abs(e.Y - _downAt.Value.Y) > d.Height Then
                _downAt = Nothing
                _pendingSingle = False
                Dim files = Selected().Select(Function(f) f.FullPath).ToArray()
                If files.Length > 0 Then DoDragDrop(New DataObject(DataFormats.FileDrop, files), DragDropEffects.Copy)
            End If
        Else
            Dim h = HitTest(e.Location)
            If h <> _hot Then _hot = h : Invalidate()
        End If
        MyBase.OnMouseMove(e)
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        If _band.HasValue Then
            _band = Nothing
            _anchor = _items.FindIndex(Function(f) _selected.Contains(f))
            Changed()
        ElseIf _pendingSingle AndAlso _downItem >= 0 AndAlso _downItem < _items.Count Then
            SelectFiles({_items(_downItem)}, False)
        End If
        _pendingSingle = False
        _downAt = Nothing
        MyBase.OnMouseUp(e)
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        If _hot >= 0 Then _hot = -1 : Invalidate()
        MyBase.OnMouseLeave(e)
    End Sub

    Protected Overrides Sub OnMouseDoubleClick(e As MouseEventArgs)
        If e.Button = MouseButtons.Left AndAlso HitTest(e.Location) >= 0 Then RaiseEvent ItemOpened(Me, EventArgs.Empty)
        MyBase.OnMouseDoubleClick(e)
    End Sub

    Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
        SetScroll(_bar.Value - e.Delta * CellH \ 240)
        MyBase.OnMouseWheel(e)
    End Sub

    ' ---------- keyboard ----------

    Protected Overrides Function IsInputKey(k As Keys) As Boolean
        Select Case k And Keys.KeyCode
            Case Keys.Left, Keys.Right, Keys.Up, Keys.Down, Keys.Home, Keys.End, Keys.PageUp, Keys.PageDown : Return True
        End Select
        Return MyBase.IsInputKey(k)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If _items.Count = 0 Then Return
        Dim i = _focus, page = Math.Max(1, Height \ CellH) * Cols
        Select Case e.KeyCode
            Case Keys.Left : i -= 1
            Case Keys.Right : i += 1
            Case Keys.Up : i -= Cols
            Case Keys.Down : i += Cols
            Case Keys.Home : i = 0
            Case Keys.End : i = _items.Count - 1
            Case Keys.PageUp : i -= page
            Case Keys.PageDown : i += page
            Case Keys.Delete : RaiseEvent RemoveWanted(Me, EventArgs.Empty) : Return
            Case Keys.Enter : If _selected.Count > 0 Then RaiseEvent ItemOpened(Me, EventArgs.Empty)
                Return
            Case Else : Return
        End Select
        e.Handled = True
        If _focus < 0 Then i = 0
        i = Math.Clamp(i, 0, _items.Count - 1)
        _focus = i
        If e.Shift AndAlso _anchor >= 0 Then
            _selected.Clear()
            For k = Math.Min(_anchor, i) To Math.Max(_anchor, i) : _selected.Add(_items(k)) : Next
        Else
            _selected.Clear()
            _selected.Add(_items(i))
            _anchor = i
        End If
        ScrollTo(i)
        Changed()
    End Sub
End Class
