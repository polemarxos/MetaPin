Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>Base of all dialogs: title, content column and a button row at the bottom.</summary>
Public Class DialogBase
    Inherits Form

    Protected ReadOnly Body As New Panel
    Protected ReadOnly Foot As New Panel
    Private ReadOnly _buttons As New List(Of Btn)

    Public Sub New(title As String, w As Integer, h As Integer)
        AutoScaleMode = AutoScaleMode.None
        Text = title
        Icon = Theme.AppIcon()
        Font = Theme.F(9.5F)
        BackColor = Theme.Panel
        ForeColor = Theme.Ink
        FormBorderStyle = FormBorderStyle.FixedDialog
        MaximizeBox = False
        MinimizeBox = False
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent
        KeyPreview = True
        ClientSize = New Size(Dip(w), Dip(h))
        Foot.Dock = DockStyle.Bottom
        Foot.Height = Dip(64)
        Foot.BackColor = Theme.Panel
        Body.Dock = DockStyle.Fill
        Body.BackColor = Theme.Panel
        Controls.Add(Body)
        Controls.Add(Foot)
    End Sub

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        Theme.TitleBar(Me)
    End Sub

    ''' <summary>Buttons are placed from right to left.</summary>
    Protected Function AddButton(text As String, kind As Look, result As DialogResult) As Btn
        Dim b As New Btn(text, Nothing, kind) With {.DialogResult = result}
        b.Width = Math.Max(b.Width, Dip(96))
        Dim right = Foot.ClientSize.Width - Dip(24)
        For Each o In _buttons : right -= o.Width + Dip(10) : Next
        b.Location = New Point(right - b.Width, Dip(12))
        b.Anchor = AnchorStyles.Right Or AnchorStyles.Top
        _buttons.Add(b)
        Foot.Controls.Add(b)
        If kind = Look.Primary AndAlso AcceptButton Is Nothing Then AcceptButton = b
        If result = DialogResult.Cancel Then CancelButton = b
        Return b
    End Function

    Protected Function AddLabel(text As String, x As Integer, y As Integer, w As Integer, h As Integer, Optional muted As Boolean = False, Optional size As Single = 9.5F, Optional bold As Boolean = False) As Label
        Dim l As New Label With {.Text = text, .AutoSize = False, .UseMnemonic = False, .Font = Theme.F(size, bold), .ForeColor = If(muted, Theme.Dim_, Theme.Ink), .Bounds = New Rectangle(Dip(x), Dip(y), Dip(w), Dip(h))}
        Body.Controls.Add(l)
        Return l
    End Function
End Class

Public Class MsgDialog
    Inherits DialogBase

    Private Sub New(title As String, message As String, icon As String, buttons As String(), kinds As Look())
        MyBase.New("MetaPin", 480, 200)
        Dim head = AddLabel(title, 76, 22, 380, 28, False, 12, True)
        Dim need = TextRenderer.MeasureText(message, Theme.F(9.5F), New Size(Dip(380), 9999), TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix).Height
        Dim titleNeed = TextRenderer.MeasureText(title, head.Font, New Size(Dip(380), 9999), TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix).Height
        head.Height = titleNeed + Dip(4)
        need = Math.Min(need, Dip(420))
        Dim text As New Label With {.Text = message, .UseMnemonic = False, .ForeColor = Theme.Dim_, .Font = Theme.F(9.5F), .Bounds = New Rectangle(Dip(76), head.Bottom + Dip(6), Dip(384), need + Dip(8))}
        Body.Controls.Add(text)
        ClientSize = New Size(ClientSize.Width, text.Bottom + Dip(16) + Foot.Height)
        AddHandler Body.Paint, Sub(s, e) Icons.Draw(e.Graphics, icon, New Rectangle(Dip(24), Dip(22), Dip(36), Dip(36)), If(icon = "warning", Theme.Danger, Theme.Accent))
        For i = buttons.Length - 1 To 0 Step -1
            AddButton(buttons(i), kinds(i), {DialogResult.OK, DialogResult.Cancel, DialogResult.Retry}(buttons.Length - 1 - i))
        Next
        If CancelButton Is Nothing Then CancelButton = DirectCast(Foot.Controls(0), IButtonControl)
    End Sub

    Public Shared Sub Info(owner As IWin32Window, title As String, message As String)
        Using d As New MsgDialog(title, message, "info", {"OK"}, {Look.Primary}) : d.ShowDialog(owner) : End Using
    End Sub

    Public Shared Sub Fail(owner As IWin32Window, title As String, message As String)
        Using d As New MsgDialog(title, message, "warning", {"OK"}, {Look.Primary}) : d.ShowDialog(owner) : End Using
    End Sub

    Public Shared Function Ask(owner As IWin32Window, title As String, message As String, yes As String, Optional danger As Boolean = False) As Boolean
        Using d As New MsgDialog(title, message, If(danger, "warning", "info"), {Lang.T("Άκυρο", "Cancel"), yes}, {Look.Normal, If(danger, Look.Danger, Look.Primary)})
            Return d.ShowDialog(owner) = DialogResult.OK
        End Using
    End Function

    ''' <summary>OK = the main choice, Retry = the second one, Cancel.</summary>
    Public Shared Function Ask3(owner As IWin32Window, title As String, message As String, second As String, main As String) As DialogResult
        Using d As New MsgDialog(title, message, "warning", {second, Lang.T("Άκυρο", "Cancel"), main}, {Look.Normal, Look.Normal, Look.Primary})
            Return d.ShowDialog(owner)
        End Using
    End Function
End Class

