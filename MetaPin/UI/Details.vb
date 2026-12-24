Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms

''' <summary>Rows of "name  value"; long values take up to three lines.</summary>
Public Class InfoLines
    Inherits Control

    Private _rows As New List(Of (Name As String, Value As String))
    Private Const Wrap As TextFormatFlags = TextFormatFlags.WordBreak Or TextFormatFlags.TextBoxControl Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        SetStyle(ControlStyles.Selectable, False)
        Font = Theme.F(9.5F)
    End Sub

    Public Sub SetRows(rows As IEnumerable(Of (Name As String, Value As String)), width As Integer)
        _rows = rows.ToList()
        Me.Width = width
        Height = _rows.Sum(Function(r) RowHeight(r.Value))
        Invalidate()
    End Sub

    Private ReadOnly Property NameWidth As Integer
        Get
            Dim named = _rows.Where(Function(r) r.Name <> "").ToList()
            Return If(named.Count = 0, 0, Math.Min(Width * 45 \ 100, named.Max(Function(r) TextWidth(r.Name, Theme.F(9))) + Dip(12)))
        End Get
    End Property

    Private Function RowHeight(v As String) As Integer
        Dim h = TextRenderer.MeasureText(v, Font, New Size(Math.Max(20, Width - NameWidth), 9999), Wrap).Height
        Return Math.Clamp(h, Dip(18), Dip(18) * 3) + Dip(4)
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        e.Graphics.Clear(Parent.BackColor)
        Dim y = 0, nw = NameWidth
        For Each r In _rows
            Dim h = RowHeight(r.Value)
            Theme.Text(e.Graphics, r.Name, Theme.F(9), New Rectangle(0, y, nw - Dip(6), Dip(18)), Theme.Dim_, LeftText)
            Theme.Text(e.Graphics, r.Value, Font, New Rectangle(nw, y, Width - nw, h - Dip(2)), Theme.Ink, Wrap)
            y += h
        Next
    End Sub
End Class

''' <summary>Picture, name and size of the selected file, or how many are selected.</summary>
Public Class HeadView
    Inherits Control

    Public Property Files As New List(Of MediaFile)
    Public Property Thumbs As ThumbStore

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        SetStyle(ControlStyles.Selectable, False)
        Height = Dip(84)
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(Parent.BackColor)
        If Files.Count = 0 Then Return
        Dim side = Dip(80)
        For i = Math.Min(2, Files.Count - 1) To 0 Step -1
            Dim r = New Rectangle(i * Dip(6), i * Dip(3), side - Dip(6), side - Dip(6))
            Dim t = Thumbs?.Get(Files(i))
            Theme.Fill(g, r, Dip(8), If(i = 0, Theme.Raised, Theme.Mix(Theme.Raised, Theme.Dim_, 0.25 * i)))
            If t IsNot Nothing Then
                Dim cut = Math.Min(t.Width, t.Height), state = g.Save()
                Using clip = Theme.Round(r, Dip(8))
                    g.SetClip(clip)
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear
                    g.DrawImage(t, r, New Rectangle((t.Width - cut) \ 2, (t.Height - cut) \ 2, cut, cut), GraphicsUnit.Pixel)
                End Using
                g.Restore(state)
            ElseIf i = 0 Then
                Icons.Draw(g, If(Files(0).IsVideo, "video", "photo"), Rectangle.Inflate(r, -Dip(22), -Dip(22)), Theme.Dim_)
            End If
        Next
        Dim x = side + Dip(16), w = Width - x
        If Files.Count = 1 Then
            Dim f = Files(0)
            Theme.Text(g, f.Name, Theme.F(11, True), New Rectangle(x, Dip(8), w, Dip(24)), Theme.Ink, LeftText)
            Dim a = f.Format.Name & "  ·  " & Fmt.Size(f.Size)
            Theme.Text(g, a, Theme.F(9), New Rectangle(x, Dip(33), w, Dip(18)), Theme.Dim_, LeftText)
            Dim b = If(f.Width > 0, f.Width & " × " & f.Height, "") & If(f.IsVideo AndAlso f.Seconds > 0, "  ·  " & Fmt.Duration(f.Seconds), "")
            Theme.Text(g, b, Theme.F(9), New Rectangle(x, Dip(51), w, Dip(18)), Theme.Dim_, LeftText)
        Else
            Theme.Text(g, Lang.Files(Files.Count), Theme.F(13, True), New Rectangle(x, Dip(12), w, Dip(26)), Theme.Ink, LeftText)
            Dim n = Files.Where(Function(f) f.Point IsNot Nothing).Count()
            Theme.Text(g, Lang.T($"{n} με τοποθεσία", $"{n} with a location"), Theme.F(9), New Rectangle(x, Dip(40), w, Dip(18)), Theme.Dim_, LeftText)
        End If
    End Sub
End Class

''' <summary>The right side of the window: what the selected files say, and the buttons that change it.</summary>
Public Class DetailsView
    Inherits Panel

    Private ReadOnly _head As New HeadView
    Private ReadOnly _none As New Label
    Private ReadOnly _tLoc, _tDate, _tInfo, _tCam As Label
    Private ReadOnly _address, _note As New Label
    Public ReadOnly Property Place As New Field(Lang.T("Συντεταγμένες ή σύνδεσμος χάρτη", "Coordinates or a map link"))
    Public ReadOnly Property Altitude As New Field("", Lang.T("Ύψος m", "Altitude m"))
    Public ReadOnly Property Direction As New Field("", Lang.T("Κατεύθ. °", "Direction °"))
    Public ReadOnly Property SaveButton As New Btn(Lang.T("Αποθήκευση τοποθεσίας", "Save location"), "check", Look.Primary)
    Public ReadOnly Property HowButton As New Choice
    Private ReadOnly _alt As New Btn("", "mountain")
    Private ReadOnly _copy As New Btn(Lang.T("Αντιγραφή", "Copy"), "copy")
    Private ReadOnly _paste As New Btn(Lang.T("Επικόλληση", "Paste"), "paste")
    Private ReadOnly _from As New Btn(Lang.T("Από άλλο αρχείο…", "From another file…"), "photo")
    Private ReadOnly _remove As New Btn(Lang.T("Αφαίρεση", "Remove"), "nopin")
    Private ReadOnly _date As New Btn(Lang.T("Αλλαγή…", "Change…"), "clock")
    Private ReadOnly _info As New Btn(Lang.T("Αλλαγή…", "Change…"), "edit")
    Private ReadOnly _tags As New Btn(Lang.T("Όλα τα πεδία…", "All tags…"), "list")
    Private ReadOnly _clean As New Btn(Lang.T("Καθαρά αντίγραφα…", "Clean copies…"), "export")
    Private ReadOnly _strip As New Btn(Lang.T("Αφαίρεση όλων των μεταδεδομένων…", "Remove all metadata…"), "trash")
    Private ReadOnly _dates, _infos, _cams As New InfoLines
    Private ReadOnly _tips As New ToolTip
    Private _files As New List(Of MediaFile)
    Private _enabled As Boolean = True

    ''' <summary>copy, paste, from, remove, date, info, tags, clean, strip, altitude</summary>
    Public Event Command As Action(Of String)

    Public Sub New()
        BackColor = Theme.Panel
        AutoScroll = True
        DoubleBuffered = True
        _tLoc = Title(Lang.T("Τοποθεσία", "Location"))
        _tDate = Title(Lang.T("Ημερομηνία λήψης", "Date taken"))
        _tInfo = Title(Lang.T("Στοιχεία", "Info"))
        _tCam = Title(Lang.T("Λήψη", "Exposure"))
        For Each l In {_none, _address, _note}
            l.AutoSize = False
            l.UseMnemonic = False
            l.Font = Theme.F(9)
            l.ForeColor = Theme.Dim_
        Next
        _none.Font = Theme.F(10)
        _none.TextAlign = ContentAlignment.MiddleCenter
        _none.Text = Lang.T("Διάλεξε φωτογραφίες ή βίντεο στα αριστερά." & vbLf & vbLf & "Κλικ στον χάρτη βάζει την καρφίτσα της νέας τοποθεσίας. Ή σύρε τα αρχεία κατευθείαν στο σημείο.",
                            "Choose photos or videos on the left." & vbLf & vbLf & "A click on the map puts the pin of the new location. Or drag the files straight to the spot.")
        HowButton.Add("no", Lang.T("Αλλαγή του πρωτότυπου", "Change the original"))
        HowButton.Add("yes", Lang.T("Αποθήκευση ως αντίγραφο", "Save as a copy"))
        For Each p In {(_copy, "copy"), (_paste, "paste"), (_from, "from"), (_remove, "remove"), (_date, "date"), (_info, "info"), (_tags, "tags"), (_clean, "clean"), (_strip, "strip"), (_alt, "altitude")}
            Dim id = p.Item2
            AddHandler p.Item1.Click, Sub() RaiseEvent Command(id)
        Next
        _tips.SetToolTip(_alt, Lang.T("Υψόμετρο εδάφους σε αυτό το σημείο", "Ground height at this spot"))
        Controls.AddRange({_none, _head, _tLoc, Place, Altitude, _alt, Direction, _address, SaveButton, HowButton, _copy, _paste, _from, _remove, _note, _tDate, _dates, _date, _tInfo, _infos, _info, _tCam, _cams, _tags, _clean, _strip})
    End Sub

    Private Shared Function Title(t As String) As Label
        Return New Label With {.Text = t, .AutoSize = False, .UseMnemonic = False, .Font = Theme.F(10.5F, True), .ForeColor = Theme.Ink, .TextAlign = ContentAlignment.MiddleLeft}
    End Function

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        Theme.Native(Me)
    End Sub

    Public Property Thumbs As ThumbStore
        Get
            Return _head.Thumbs
        End Get
        Set(value As ThumbStore)
            _head.Thumbs = value
        End Set
    End Property

    Public Sub RefreshPicture()
        _head.Invalidate()
    End Sub

    Public Property Address As String
        Get
            Return _address.Text
        End Get
        Set(value As String)
            If _address.Text = value Then Return
            _address.Text = value
            Arrange()
        End Set
    End Property

    Private Shared Function Common(values As IEnumerable(Of String)) As String
        Dim l = values.Distinct().ToList()
        Return If(l.Count = 1, l(0), Lang.T("διαφορετικά", "different"))
    End Function

    Public Shared Function FieldName(f As TextField) As String
        Return {Lang.T("Δημιουργός", "Author"), Lang.T("Πνευματικά δικαιώματα", "Copyright"), Lang.T("Τίτλος", "Title"), Lang.T("Περιγραφή", "Description"), Lang.T("Κατασκευαστής", "Make"), Lang.T("Μοντέλο", "Model")}(f)
    End Function

    Public Sub SetFiles(files As List(Of MediaFile))
        _files = files
        _head.Files = files
        _head.Invalidate()
        Place.Box.PlaceholderText = If(files.Where(Function(f) f.Point IsNot Nothing).Count() > 1, Lang.T("Διαφορετικές τοποθεσίες", "Different locations"), Lang.T("Συντεταγμένες ή σύνδεσμος χάρτη", "Coordinates or a map link"))
        Dim bad = files.Where(Function(f) f.ReadError <> "").ToList()
        Dim fixed = files.Where(Function(f) Not f.Format.Writable).ToList()
        _note.ForeColor = If(bad.Count > 0, Theme.Danger, Theme.Dim_)
        _note.Text = If(files.Count = 1 AndAlso bad.Count = 1, bad(0).ReadError,
                     If(bad.Count > 0, Lang.T($"{Lang.Files(bad.Count)} δεν διαβάζονται", $"{Lang.Files(bad.Count)} can't be read"),
                     If(files.Count > 0 AndAlso fixed.Count = files.Count, Lang.T($"Τα αρχεία {fixed(0).Format.Name} διαβάζονται, αλλά δεν αλλάζουν.", $"{fixed(0).Format.Name} files can be read but not changed."), "")))
        SetEnabled(_enabled)
        Arrange()
    End Sub

    Public Sub SetEnabled(on_ As Boolean)
        _enabled = on_
        Dim can = on_ AndAlso _files.Any(Function(f) f.Format.Writable AndAlso f.ReadError = "")
        For Each b In {_paste, _from, _date, _info, _clean} : b.Enabled = can : Next
        _remove.Enabled = can AndAlso _files.Any(Function(f) f.Point IsNot Nothing)
        _strip.Enabled = can AndAlso _files.Any(Function(f) f.Format.Writable AndAlso Not f.Format.IsRaw)
        _tags.Enabled = on_ AndAlso _files.Count = 1 AndAlso _files(0).ReadError = ""
        Place.Enabled = can : Altitude.Enabled = can : HowButton.Enabled = on_
        Direction.Enabled = can AndAlso _files.Any(Function(f) Not f.IsVideo)
    End Sub

    Public Sub SetDraft(hasPoint As Boolean, canSave As Boolean)
        SaveButton.Enabled = canSave AndAlso _enabled AndAlso _files.Any(Function(f) f.Format.Writable AndAlso f.ReadError = "")
        _copy.Enabled = hasPoint
        _alt.Enabled = hasPoint AndAlso _enabled
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        Arrange()
    End Sub

    Private _arranging As Boolean

    Public Sub Arrange()
        If _arranging OrElse Width < Dip(120) Then Return
        _arranging = True
        SuspendLayout()
        Dim any = _files.Count > 0, one = _files.Count = 1
        Dim pad = Dip(18), w = Width - 2 * pad - SystemInformation.VerticalScrollBarWidth + Dip(8), top = AutoScrollPosition.Y
        Dim y = Dip(16) + top
        _none.Visible = Not any
        _none.SetBounds(pad, Dip(60), Width - 2 * pad, Dip(200))
        For Each c As Control In Controls
            If c IsNot _none Then c.Visible = any
        Next
        If any Then
            Dim put = Sub(c As Control, h As Integer, gap As Integer)
                          c.SetBounds(pad, y, w, h)
                          y += h + gap
                      End Sub
            put(_head, Dip(84), Dip(12))
            _note.Visible = _note.Text <> ""
            If _note.Visible Then put(_note, TextRenderer.MeasureText(_note.Text, _note.Font, New Size(w, 9999), TextFormatFlags.WordBreak).Height + Dip(2), Dip(10))
            put(_tLoc, Dip(24), Dip(6))
            put(Place, Dip(36), Dip(8))
            Dim bw = Dip(36), half = (w - bw - Dip(16)) \ 2 - Dip(12)
            Altitude.SetBounds(pad, y, half + Dip(10), Dip(36))
            _alt.SetBounds(Altitude.Right + Dip(6), y, bw, Dip(36))
            Direction.SetBounds(_alt.Right + Dip(10), y, pad + w - _alt.Right - Dip(10), Dip(36))
            y += Dip(44)
            _address.Visible = _address.Text <> ""
            If _address.Visible Then put(_address, Math.Min(Dip(36), TextRenderer.MeasureText(_address.Text, _address.Font, New Size(w, 9999), TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix).Height + Dip(2)), Dip(8))
            put(SaveButton, Dip(40), Dip(8))
            put(HowButton, Dip(32), Dip(8))
            Dim g2 = (w - Dip(8)) \ 2
            _copy.SetBounds(pad, y, g2, Dip(34)) : _paste.SetBounds(pad + w - g2, y, g2, Dip(34)) : y += Dip(42)
            Dim rw = _remove.Width
            _remove.Fit() : rw = Math.Max(_remove.Width, Dip(96))
            _from.SetBounds(pad, y, w - rw - Dip(8), Dip(34)) : _remove.SetBounds(pad + w - rw, y, rw, Dip(34)) : y += Dip(34) + Dip(20)

            put(_tDate, Dip(24), Dip(6))
            Dim dated = _files.Where(Function(f) f.Taken.HasValue).ToList()
            Dim rows As New List(Of (String, String))
            If dated.Count = 0 Then
                rows.Add(("", Lang.T("Χωρίς ημερομηνία", "No date")))
            ElseIf one Then
                rows.Add(("", Fmt.DateTime(dated(0).Taken.Value) & If(dated(0).Offset.HasValue, "  (" & Fmt.Offset(dated(0).Offset.Value) & ")", "")))
            Else
                Dim a = dated.Min(Function(f) f.Taken.Value), b = dated.Max(Function(f) f.Taken.Value)
                rows.Add((Lang.T("Από", "From"), Fmt.DateTime(a)))
                rows.Add((Lang.T("Έως", "To"), Fmt.DateTime(b)))
                If dated.Count < _files.Count Then rows.Add(("", Lang.T($"{_files.Count - dated.Count} χωρίς ημερομηνία", $"{_files.Count - dated.Count} without a date")))
            End If
            _dates.SetRows(rows, w) : put(_dates, _dates.Height, Dip(6))
            _date.SetBounds(pad, y, _date.Width, Dip(34)) : y += Dip(34) + Dip(20)

            put(_tInfo, Dip(24), Dip(6))
            rows = New List(Of (String, String))
            For Each f As TextField In [Enum].GetValues(Of TextField)()
                Dim field = f, v = Common(_files.Select(Function(m) m.GetText(field)))
                If v <> "" Then rows.Add((FieldName(f), v))
            Next
            If rows.Count = 0 Then rows.Add(("", Lang.T("Χωρίς δημιουργό, τίτλο ή περιγραφή", "No author, title or description")))
            _infos.SetRows(rows, w) : put(_infos, _infos.Height, Dip(6))
            _info.SetBounds(pad, y, _info.Width, Dip(34)) : y += Dip(34) + Dip(20)

            Dim cam = one AndAlso (_files(0).Exposure <> "" OrElse _files(0).Lens <> "")
            _tCam.Visible = cam : _cams.Visible = cam
            If cam Then
                put(_tCam, Dip(24), Dip(6))
                rows = New List(Of (String, String))
                If _files(0).Exposure <> "" Then rows.Add(("", _files(0).Exposure))
                If _files(0).Lens <> "" Then rows.Add(("", _files(0).Lens))
                _cams.SetRows(rows, w) : put(_cams, _cams.Height, Dip(14))
            End If
            _tags.Visible = one
            If one Then put(_tags, Dip(34), Dip(8))
            put(_clean, Dip(34), Dip(8))
            put(_strip, Dip(34), Dip(16))
        End If
        AutoScrollMinSize = New Size(0, If(any, y - top, 0))
        ResumeLayout()
        _arranging = False
    End Sub
End Class
