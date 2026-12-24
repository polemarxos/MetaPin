Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms

Public Enum Look
    Normal
    Primary
    Danger
    Ghost
End Enum

''' <summary>Rounded button with an optional icon; can also stay pressed (Checked).</summary>
Public Class Btn
    Inherits Button

    Private _hover As Boolean, _down As Boolean, _checked As Boolean
    Public Property IconName As String
    Public Property Kind As Look = Look.Normal
    Public Property Circle As Boolean
    Public Property ShowArrow As Boolean
    Public Property IconSize As Integer = 18

    Public Property Checked As Boolean
        Get
            Return _checked
        End Get
        Set(value As Boolean)
            If _checked = value Then Return
            _checked = value
            Invalidate()
        End Set
    End Property

    Public Sub New(Optional text As String = "", Optional icon As String = Nothing, Optional kind As Look = Look.Normal)
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        Me.Text = text
        IconName = icon
        Me.Kind = kind
        Font = Theme.F(9.5F, True)
        Height = Dip(36)
        FlatStyle = FlatStyle.Flat
        FlatAppearance.BorderSize = 0
        Cursor = Cursors.Hand
        UseMnemonic = False
        Fit()
    End Sub

    ''' <summary>Makes the button as wide as its text needs.</summary>
    Public Sub Fit()
        Dim w = If(Text = "", 0, TextWidth(Text, Font))
        If IconName IsNot Nothing Then w += Dip(IconSize) + If(Text = "", 0, Dip(8))
        If ShowArrow Then w += Dip(20)
        Width = w + Dip(If(Text = "", 18, 28))
    End Sub

    Protected Overrides Sub OnMouseEnter(e As EventArgs)
        _hover = True : Invalidate() : MyBase.OnMouseEnter(e)
    End Sub
    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        _hover = False : Invalidate() : MyBase.OnMouseLeave(e)
    End Sub
    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        _down = True : Invalidate() : MyBase.OnMouseDown(e)
    End Sub
    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        _down = False : Invalidate() : MyBase.OnMouseUp(e)
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(If(Parent Is Nothing, Theme.Back, Parent.BackColor))
        Dim fill = Theme.Raised, ink = Theme.Ink
        Select Case Kind
            Case Look.Primary : fill = Theme.Accent : ink = Color.White
            Case Look.Danger : fill = Theme.Danger : ink = Color.White
            Case Look.Ghost : fill = If(Parent Is Nothing, Theme.Back, Parent.BackColor) : ink = Theme.Dim_
        End Select
        If Checked Then fill = Theme.AccentSoft : ink = If(Theme.Dark, Color.FromArgb(180, 196, 255), Theme.Accent)
        If Not Enabled Then
            fill = Theme.Mix(fill, If(Parent Is Nothing, Theme.Back, Parent.BackColor), 0.6)
            ink = Theme.Mix(ink, fill, 0.55)
        ElseIf _down OrElse _hover Then
            If Kind = Look.Primary OrElse Kind = Look.Danger Then
                fill = Theme.Mix(fill, Color.White, If(_down, 0.04, 0.12))
            ElseIf Not Checked Then
                fill = If(_down, Theme.Line, Theme.Hover)
                ink = Theme.Ink
            End If
        End If
        Dim r = New Rectangle(0, 0, Width, Height)
        If Circle Then
            Theme.Fill(g, New Rectangle(0, 0, Width - 1, Height - 1), Height \ 2, fill)
        Else
            Theme.Fill(g, New Rectangle(0, 0, Width - 1, Height - 1), Dip(8), fill)
        End If
        If Focused AndAlso ShowFocusCues Then Theme.Border(g, r, If(Circle, Height \ 2, Dip(8)), Theme.Accent)
        Dim isz = Dip(IconSize)
        Dim tw = If(Text = "", 0, TextWidth(Text, Font))
        Dim total = tw + If(IconName Is Nothing, 0, isz + If(tw > 0, Dip(8), 0)) + If(ShowArrow, Dip(20), 0)
        Dim x = Math.Max(Dip(8), (Width - total) \ 2)
        If Text = "" Then x = (Width - isz) \ 2
        If ShowArrow Then x = Dip(14)
        If IconName IsNot Nothing Then
            Icons.Draw(g, IconName, New Rectangle(x, (Height - isz) \ 2, isz, isz), ink)
            x += isz + Dip(8)
        End If
        Dim room = Width - x - Dip(6) - If(ShowArrow, Dip(18), 0)
        If tw > 0 Then Theme.Text(g, Text, Font, New Rectangle(x, 0, room, Height - Dip(1)), ink, LeftText)
        If ShowArrow Then Icons.Draw(g, "down", New Rectangle(Width - Dip(24), (Height - Dip(16)) \ 2, Dip(16), Dip(16)), ink)
    End Sub
End Class

''' <summary>A button that opens a list of choices.</summary>
Public Class Choice
    Inherits Btn

    Private ReadOnly _keys As New List(Of String)
    Private ReadOnly _names As New List(Of String)
    Private _index As Integer = -1
    Public Event Changed As EventHandler

    Public Sub New()
        ShowArrow = True
        Font = Theme.F(9.5F)
    End Sub

    Public Sub Add(key As String, name As String)
        _keys.Add(key)
        _names.Add(name)
    End Sub

    Public Property Value As String
        Get
            Return If(_index < 0, "", _keys(_index))
        End Get
        Set(v As String)
            _index = _keys.IndexOf(v)
            If _index < 0 Then _index = 0
            Text = _names(_index)
            Invalidate()
        End Set
    End Property

    Protected Overrides Sub OnClick(e As EventArgs)
        MyBase.OnClick(e)
        Dim m As New ContextMenuStrip With {.ShowImageMargin = True}
        For i = 0 To _keys.Count - 1
            Dim k = i
            Dim item As New ToolStripMenuItem(_names(i).Replace("&", "&&")) With {.Checked = (i = _index)}
            AddHandler item.Click, Sub()
                                       If k = _index Then Return
                                       Value = _keys(k)
                                       RaiseEvent Changed(Me, EventArgs.Empty)
                                   End Sub
            m.Items.Add(item)
        Next
        Theme.StyleMenu(m)
        AddHandler m.Closed, Sub() BeginInvoke(Sub() m.Dispose())
        m.Show(Me, 0, Height + 2)
    End Sub
End Class


''' <summary>A text box with a rounded border and an optional label inside, on the left.</summary>
Public Class Field
    Inherits Panel

    Public ReadOnly Property Box As New TextBox
    Private _label As String = ""
    Public Event Entered As EventHandler
    Public Event Edited As EventHandler
    Private _quiet As Boolean

    Public Sub New(Optional placeholder As String = "", Optional label As String = "", Optional multiline As Boolean = False)
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        _label = label
        Box.BorderStyle = BorderStyle.None
        Box.Font = Theme.F(10)
        Box.PlaceholderText = placeholder
        Box.BackColor = Theme.Raised
        Box.ForeColor = Theme.Ink
        Box.Multiline = multiline
        Box.AcceptsReturn = multiline
        Controls.Add(Box)
        Height = If(multiline, Dip(84), Dip(36))
        Cursor = Cursors.IBeam
        AddHandler Box.GotFocus, Sub() Invalidate()
        AddHandler Box.LostFocus, Sub() Invalidate()
        AddHandler Box.TextChanged, Sub() If Not _quiet Then RaiseEvent Edited(Me, EventArgs.Empty)
        AddHandler Box.HandleCreated, Sub() Theme.Native(Box)
        AddHandler Box.KeyDown, Sub(s, e)
                                    If e.KeyCode = Keys.Enter AndAlso Not Box.Multiline Then
                                        e.SuppressKeyPress = True
                                        RaiseEvent Entered(Me, EventArgs.Empty)
                                    End If
                                End Sub
    End Sub

    ''' <summary>The text; setting it does not raise Edited.</summary>
    Public Property Value As String
        Get
            Return Box.Text
        End Get
        Set(v As String)
            _quiet = True
            Box.Text = v
            _quiet = False
        End Set
    End Property

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        MyBase.OnLayout(e)
        Dim left = Dip(10) + If(_label = "", 0, TextWidth(_label, Theme.F(9)) + Dip(8))
        If Box.Multiline Then
            Box.SetBounds(left, Dip(8), Width - left - Dip(6), Height - Dip(16))
        Else
            Box.SetBounds(left, (Height - Box.PreferredHeight) \ 2 + Dip(1), Math.Max(10, Width - left - Dip(8)), Box.PreferredHeight)
        End If
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        Box.Focus()
        MyBase.OnMouseDown(e)
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        e.Graphics.Clear(If(Parent Is Nothing, Theme.Panel, Parent.BackColor))
        Theme.Fill(e.Graphics, New Rectangle(0, 0, Width - 1, Height - 1), Dip(8), Theme.Raised)
        Theme.Border(e.Graphics, New Rectangle(0, 0, Width, Height), Dip(8), If(Box.Focused, Theme.Accent, Theme.Line))
        If _label <> "" Then Theme.Text(e.Graphics, _label, Theme.F(9), New Rectangle(Dip(10), 0, Width, Height), Theme.Dim_, LeftText)
    End Sub
End Class
