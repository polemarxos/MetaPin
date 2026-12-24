Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms

''' <summary>Colours, fonts and drawing helpers shared by all windows.</summary>
Public NotInheritable Class Theme
    Private Declare Function DwmSetWindowAttribute Lib "dwmapi" (hwnd As IntPtr, attribute As Integer, ByRef value As Integer, size As Integer) As Integer
    Private Declare Unicode Function SetWindowTheme Lib "uxtheme" (hWnd As IntPtr, app As String, ids As String) As Integer

    Public Shared Property Dark As Boolean = True

    Private Shared Function Pick(d As Integer, l As Integer) As Color
        Return Color.FromArgb(255, Color.FromArgb(If(Dark, d, l)))
    End Function

    Public Shared ReadOnly Property Back As Color
        Get
            Return Pick(&H12151C, &HF1F3F7)
        End Get
    End Property
    Public Shared ReadOnly Property Panel As Color
        Get
            Return Pick(&H1A1F29, &HFFFFFF)
        End Get
    End Property
    Public Shared ReadOnly Property Raised As Color
        Get
            Return Pick(&H262D3A, &HE9ECF2)
        End Get
    End Property
    Public Shared ReadOnly Property Hover As Color
        Get
            Return Pick(&H333C4C, &HDCE1EA)
        End Get
    End Property
    Public Shared ReadOnly Property Line As Color
        Get
            Return Pick(&H2C3443, &HD9DEE7)
        End Get
    End Property
    Public Shared ReadOnly Property Ink As Color
        Get
            Return Pick(&HEEF1F6, &H1B2130)
        End Get
    End Property
    Public Shared ReadOnly Property Dim_ As Color
        Get
            Return Pick(&H9AA5B8, &H5A6579)
        End Get
    End Property
    Public Shared ReadOnly Property Accent As Color
        Get
            Return Pick(&H5B7CFA, &H4F46E5)
        End Get
    End Property
    Public Shared ReadOnly Property AccentSoft As Color
        Get
            Return Pick(&H25305A, &HE0E7FF)
        End Get
    End Property
    Public Shared ReadOnly Property Danger As Color
        Get
            Return Pick(&HF0566B, &HC92A42)
        End Get
    End Property

    ''' <summary>The orange of the pin.</summary>
    Public Shared ReadOnly Property Pin As Color
        Get
            Return Pick(&HFB923C, &HF97316)
        End Get
    End Property

    Public Shared Function Mix(a As Color, b As Color, t As Double) As Color
        Return Color.FromArgb(255, CInt(a.R + (CInt(b.R) - a.R) * t), CInt(a.G + (CInt(b.G) - a.G) * t), CInt(a.B + (CInt(b.B) - a.B) * t))
    End Function

    ' ---------- size ----------

    Private Shared ReadOnly _fonts As New Dictionary(Of String, Font)

    Public Shared Function F(points As Single, Optional bold As Boolean = False) As Font
        Dim key = points & If(bold, "b", "")
        Dim r As Font = Nothing
        If Not _fonts.TryGetValue(key, r) Then
            r = If(bold, New Font("Segoe UI Semibold", points), New Font("Segoe UI", points))
            _fonts(key) = r
        End If
        Return r
    End Function

    Private Shared _icon As Icon

    Public Shared Function AppIcon() As Icon
        If _icon Is Nothing Then
            Using st = GetType(Theme).Assembly.GetManifestResourceStream("app.ico")
                _icon = New Icon(st)
            End Using
        End If
        Return _icon
    End Function

    Public Shared Function Logo(size As Integer) As Bitmap
        Using ms = GetType(Theme).Assembly.GetManifestResourceStream("app.ico"), i = New Icon(ms, 256, 256), src = i.ToBitmap()
            Dim b As New Bitmap(size, size)
            Using g = Graphics.FromImage(b)
                g.InterpolationMode = InterpolationMode.HighQualityBicubic
                g.PixelOffsetMode = PixelOffsetMode.HighQuality
                g.DrawImage(src, 0, 0, size, size)
            End Using
            Return b
        End Using
    End Function

    Public Shared Function Round(r As Rectangle, radius As Integer) As GraphicsPath
        Dim p As New GraphicsPath
        Dim d = Math.Min(radius * 2, Math.Min(r.Width, r.Height))
        If d <= 1 Then
            p.AddRectangle(r)
            Return p
        End If
        p.AddArc(r.X, r.Y, d, d, 180, 90)
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90)
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90)
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90)
        p.CloseFigure()
        Return p
    End Function

    Public Shared Sub Fill(g As Graphics, r As Rectangle, radius As Integer, c As Color)
        If r.Width <= 0 OrElse r.Height <= 0 Then Return
        Dim old = g.SmoothingMode
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using p = Round(r, radius), b As New SolidBrush(c)
            g.FillPath(b, p)
        End Using
        g.SmoothingMode = old
    End Sub

    Public Shared Sub Border(g As Graphics, r As Rectangle, radius As Integer, c As Color)
        Dim old = g.SmoothingMode
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using p = Round(New Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), radius), pen As New Pen(c)
            g.DrawPath(pen, p)
        End Using
        g.SmoothingMode = old
    End Sub


    Public Shared Sub Text(g As Graphics, t As String, font As Font, r As Rectangle, c As Color, flags As TextFormatFlags)
        ' without this flag, text in a buffer for one list row lands outside it
        TextRenderer.DrawText(g, t, font, r, c, flags Or TextFormatFlags.PreserveGraphicsTranslateTransform)
    End Sub


    ' ---------- windows ----------

    Public Shared Sub TitleBar(form As Form)
        Try
            Dim v = If(Dark, 1, 0)
            DwmSetWindowAttribute(form.Handle, 20, v, 4)
        Catch
        End Try
    End Sub

    Public Shared Sub Native(c As Control)
        Try
            SetWindowTheme(c.Handle, If(Dark, "DarkMode_Explorer", "Explorer"), Nothing)
        Catch
        End Try
    End Sub

    Public Shared Sub StyleMenu(m As ContextMenuStrip)
        m.Renderer = New MenuRenderer
        m.BackColor = Raised
        m.ForeColor = Ink
        m.Font = F(9.5F)
        For Each i As ToolStripItem In m.Items
            i.ForeColor = Ink
            i.Padding = New Padding(0, Dip(3), 0, Dip(3))
        Next
    End Sub

    Private Class MenuRenderer
        Inherits ToolStripProfessionalRenderer

        Protected Overrides Sub OnRenderToolStripBackground(e As ToolStripRenderEventArgs)
            e.Graphics.Clear(Raised)
        End Sub
        Protected Overrides Sub OnRenderImageMargin(e As ToolStripRenderEventArgs)
        End Sub
        Protected Overrides Sub OnRenderToolStripBorder(e As ToolStripRenderEventArgs)
            Using p As New Pen(Line)
                e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1)
            End Using
        End Sub
        Protected Overrides Sub OnRenderMenuItemBackground(e As ToolStripItemRenderEventArgs)
            If e.Item.Selected AndAlso e.Item.Enabled Then
                Using b As New SolidBrush(Hover)
                    e.Graphics.FillRectangle(b, New Rectangle(2, 0, e.Item.Width - 4, e.Item.Height))
                End Using
            End If
        End Sub
        Protected Overrides Sub OnRenderItemText(e As ToolStripItemTextRenderEventArgs)
            e.TextColor = If(e.Item.Enabled, Ink, Dim_)
            MyBase.OnRenderItemText(e)
        End Sub
        Protected Overrides Sub OnRenderSeparator(e As ToolStripSeparatorRenderEventArgs)
            Using p As New Pen(Line)
                e.Graphics.DrawLine(p, Dip(8), e.Item.Height \ 2, e.Item.Width - Dip(8), e.Item.Height \ 2)
            End Using
        End Sub
        Protected Overrides Sub OnRenderItemCheck(e As ToolStripItemImageRenderEventArgs)
            Dim h = e.Item.Height
            Icons.Draw(e.Graphics, "check", New Rectangle(Dip(6), (h - Dip(16)) \ 2, Dip(16), Dip(16)), Accent)
        End Sub
    End Class
End Class

''' <summary>Names used in all windows.</summary>
Public Module UiShort
    Private _scale As Single

    ''' <summary>Pixels for a size given at 100 % display scaling.</summary>
    Public Function Dip(n As Double) As Integer
        If _scale = 0 Then
            Using g = Graphics.FromHwnd(IntPtr.Zero)
                _scale = g.DpiX / 96.0F
            End Using
        End If
        Return CInt(Math.Round(n * _scale))
    End Function

    Public Const LeftText As TextFormatFlags = TextFormatFlags.Left Or TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine
    Public Const CenterText As TextFormatFlags = TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine
    Public Const RightText As TextFormatFlags = TextFormatFlags.Right Or TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine

    Public Function TextWidth(t As String, font As Font) As Integer
        Return TextRenderer.MeasureText(t, font, New Size(9999, 99), TextFormatFlags.NoPadding Or TextFormatFlags.NoPrefix Or TextFormatFlags.SingleLine).Width
    End Function
End Module

''' <summary>Line icons on a 24 x 24 grid: P = open line, Z = closed line, F = filled shape, C = circle, D = filled circle, A = arc.</summary>
Public Module Icons
    Private ReadOnly Shapes As New Dictionary(Of String, String) From {
        {"check", "P 5 12.5 10 17.5 19 7"}, {"down", "P 7 10 12 15 17 10"}, {"close", "P 6 6 18 18;P 18 6 6 18"}, {"plus", "P 12 5 12 19;P 5 12 19 12"}, {"minus", "P 5 12 19 12"},
        {"gear", "P 4 7 20 7;P 4 12 20 12;P 4 17 20 17;D 9 7 2.6;D 15 12 2.6;D 8 17 2.6"}, {"folder", "Z 3 6 9 6 11 8 21 8 21 19 3 19"},
        {"photo", "Z 3 5 21 5 21 19 3 19;D 8 10 1.8;P 4 18 11 12 14 15 17 12 20 15"}, {"video", "Z 3 6 15 6 15 18 3 18;F 16 10.5 21 7 21 17 16 13.5"},
        {"pin", "A 6 3 12 12 160 220;P 6.4 11 12 21;P 17.6 11 12 21;C 12 9 2"}, {"nopin", "A 6 3 12 12 160 220;P 6.4 11 12 21;P 17.6 11 12 21;P 4 4 20 20"},
        {"route", "D 6 18 2.4;D 18 6 2.4;P 6 18 6 12 18 12 18 6"}, {"clock", "C 12 12 9;P 12 7 12 12 16 14"}, {"undo", "P 9 5 4 10 9 15;P 4 10 15 10 20 14 18 19"},
        {"copy", "Z 9 9 20 9 20 20 9 20;P 15 9 15 4 4 4 4 15 9 15"}, {"paste", "Z 5 5 19 5 19 21 5 21;F 9 3 15 3 15 7 9 7;P 9 12 15 12;P 9 16 15 16"},
        {"edit", "Z 5 19 5.5 15 15.5 5 19 8.5 9 18.5"}, {"trash", "P 5 7 19 7;P 9 7 9 4 15 4 15 7;P 7 7 8 20 16 20 17 7"},
        {"list", "P 9 6 20 6;P 9 12 20 12;P 9 18 20 18;D 5 6 1.2;D 5 12 1.2;D 5 18 1.2"}, {"search", "C 10.5 10.5 6;P 15 15 20 20"},
        {"clean", "Z 4 4 14 4 14 20 4 20;P 17 8 20 11 17 14;P 9 11 20 11"}, {"mountain", "Z 2 19 9 7 13 13 16 9 22 19"}, {"fit", "P 4 9 4 4 9 4;P 15 4 20 4 20 9;P 20 15 20 20 15 20;P 9 20 4 20 4 15"},
        {"export", "P 12 4 12 15;P 7 10 12 15 17 10;P 5 20 19 20"}, {"info", "C 12 12 9;P 12 11 12 17;D 12 7.5 1.2"}, {"warning", "Z 12 3 22 20 2 20;P 12 10 12 14.5;D 12 17.3 1.1"}}

    Public Sub Draw(g As Graphics, name As String, r As Rectangle, c As Color)
        Dim shape As String = Nothing
        If name Is Nothing OrElse Not Shapes.TryGetValue(name, shape) Then Return
        Dim state = g.Save()
        g.SmoothingMode = SmoothingMode.AntiAlias
        g.TranslateTransform(r.X, r.Y)
        g.ScaleTransform(r.Width / 24.0F, r.Height / 24.0F)
        Using pen As New Pen(c, 1.9F) With {.StartCap = LineCap.Round, .EndCap = LineCap.Round, .LineJoin = LineJoin.Round}, b As New SolidBrush(c)
            For Each part In shape.Split(";"c)
                Dim v = part.Substring(2).Split(" "c).Select(Function(x) Single.Parse(x, Globalization.CultureInfo.InvariantCulture)).ToArray()
                Select Case part(0)
                    Case "C"c : g.DrawEllipse(pen, v(0) - v(2), v(1) - v(2), v(2) * 2, v(2) * 2)
                    Case "D"c : g.FillEllipse(b, v(0) - v(2), v(1) - v(2), v(2) * 2, v(2) * 2)
                    Case "E"c : g.DrawEllipse(pen, v(0), v(1), v(2), v(3))
                    Case "A"c : g.DrawArc(pen, v(0), v(1), v(2), v(3), v(4), v(5))
                    Case Else
                        Dim pts(v.Length \ 2 - 1) As PointF
                        For i = 0 To pts.Length - 1 : pts(i) = New PointF(v(i * 2), v(i * 2 + 1)) : Next
                        If part(0) = "F"c Then
                            g.FillPolygon(b, pts)
                        ElseIf part(0) = "Z"c Then
                            g.DrawPolygon(pen, pts)
                        Else
                            g.DrawLines(pen, pts)
                        End If
                End Select
            Next
        End Using
        g.Restore(state)
    End Sub
End Module
