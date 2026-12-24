Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.Json
Imports System.Text.RegularExpressions
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>A list whose rows are painted by a function, without flicker.</summary>
Public Class RowList
    Inherits ListBox

    Public Property PaintRow As Action(Of Graphics, Object, Rectangle, Boolean)

    Public Sub New(rowHeight As Integer)
        DrawMode = DrawMode.OwnerDrawFixed
        ItemHeight = Dip(rowHeight)
        BorderStyle = BorderStyle.None
        IntegralHeight = False
        BackColor = Theme.Back
        ForeColor = Theme.Ink
        DoubleBuffered = True
    End Sub

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        Theme.Native(Me)
    End Sub

    Protected Overrides Sub OnDrawItem(e As DrawItemEventArgs)
        If e.Index < 0 OrElse e.Index >= Items.Count OrElse e.Bounds.Width <= 0 OrElse e.Bounds.Height <= 0 Then Return
        Using buf = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds)
            Dim sel = (e.State And DrawItemState.Selected) <> 0
            Using b As New SolidBrush(If(sel, Theme.AccentSoft, BackColor))
                buf.Graphics.FillRectangle(b, e.Bounds)
            End Using
            PaintRow?.Invoke(buf.Graphics, Items(e.Index), e.Bounds, sel)
            buf.Render(e.Graphics)
        End Using
    End Sub
End Class

Public Module Zones
    ''' <summary>Fills a choice with "" (automatic) and the time zones in use on Earth.</summary>
    Public Sub Fill(c As Choice, auto As String)
        c.Add("", auto)
        Dim odd = {-570, -210, 210, 270, 330, 345, 390, 525, 570, 630, 765}
        For Each m In Enumerable.Range(-12, 27).Select(Function(h) h * 60).Concat(odd).OrderBy(Function(x) x)
            c.Add(m.ToString(CultureInfo.InvariantCulture), Fmt.Offset(TimeSpan.FromMinutes(m)))
        Next
    End Sub

    Public Function Read(c As Choice) As TimeSpan?
        Return If(c.Value = "", CType(Nothing, TimeSpan?), TimeSpan.FromMinutes(Integer.Parse(c.Value, CultureInfo.InvariantCulture)))
    End Function
End Module

''' <summary>Sets the date taken, or moves the dates of all files by the same amount.</summary>
Public Class DateDialog
    Inherits DialogBase

    Private ReadOnly _files As List(Of MediaFile)
    Private ReadOnly _set As New Btn(Lang.T("Ορισμός", "Set")), _shift As New Btn(Lang.T("Μετατόπιση", "Shift"))
    Private ReadOnly _p1 As New Panel, _p2 As New Panel
    Private ReadOnly _day As New Field("24/12/2026", Lang.T("Ημερομηνία", "Date")), _time As New Field("18:30:00", Lang.T("Ώρα", "Time"))
    Private ReadOnly _zone As New Choice, _way As New Choice
    Private ReadOnly _n As Field() = {New Field("0", Lang.T("Ημέρες", "Days")), New Field("0", Lang.T("Ώρες", "Hours")), New Field("0", Lang.T("Λεπτά", "Minutes")), New Field("0", Lang.T("Δευτ.", "Seconds"))}
    Private ReadOnly _preview As Label
    Private ReadOnly _ok As Btn
    Public ReadOnly Property Edit As MetaEdit

    Public Sub New(files As List(Of MediaFile))
        MyBase.New(Lang.T("Ημερομηνία λήψης", "Date taken"), 500, 330)
        _files = files
        _set.Bounds = New Rectangle(Dip(24), Dip(20), Dip(220), Dip(36)) : _shift.Bounds = New Rectangle(Dip(256), Dip(20), Dip(220), Dip(36))
        Body.Controls.AddRange({_set, _shift})
        For Each p In {_p1, _p2}
            p.Bounds = New Rectangle(Dip(24), Dip(70), Dip(452), Dip(130))
            p.BackColor = Theme.Panel
            Body.Controls.Add(p)
        Next
        _day.Bounds = New Rectangle(0, 0, Dip(250), Dip(36)) : _time.Bounds = New Rectangle(Dip(262), 0, Dip(190), Dip(36))
        Zones.Fill(_zone, Lang.T("Ζώνη ώρας: όπως το αρχείο", "Time zone: as in the file"))
        _zone.Value = ""
        _zone.Bounds = New Rectangle(0, Dip(46), Dip(250), Dip(36))
        _p1.Controls.AddRange({_day, _time, _zone})
        _way.Add("1", Lang.T("Αργότερα", "Later")) : _way.Add("-1", Lang.T("Νωρίτερα", "Earlier"))
        _way.Value = "1"
        _way.Bounds = New Rectangle(0, 0, Dip(150), Dip(36))
        _p2.Controls.Add(_way)
        For i = 0 To 3
            _n(i).Bounds = New Rectangle((i Mod 2) * Dip(231), Dip(46) + (i \ 2) * Dip(44), Dip(221), Dip(36))
            _p2.Controls.Add(_n(i))
            AddHandler _n(i).Edited, Sub() Work()
        Next
        _preview = AddLabel("", 24, 208, 452, 44, True, 9)
        Dim first = files.FirstOrDefault(Function(f) f.Taken.HasValue)
        If first IsNot Nothing Then
            _day.Value = first.Taken.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            _time.Value = first.Taken.Value.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
        End If
        AddHandler _day.Edited, Sub() Work()
        AddHandler _time.Edited, Sub() Work()
        AddHandler _zone.Changed, Sub() Work()
        AddHandler _way.Changed, Sub() Work()
        AddHandler _set.Click, Sub() Turn(False)
        AddHandler _shift.Click, Sub() Turn(True)
        AddButton(Lang.T("Άκυρο", "Cancel"), Look.Normal, DialogResult.Cancel)
        _ok = AddButton(Lang.T("Αποθήκευση", "Save"), Look.Primary, DialogResult.OK)
        Turn(files.Count > 1 AndAlso first IsNot Nothing)
    End Sub

    Public Sub Turn(shift As Boolean)
        _shift.Checked = shift : _set.Checked = Not shift
        _p2.Visible = shift : _p1.Visible = Not shift
        Work()
    End Sub

    Public Shared Function ParseDay(s As String) As Date?
        Dim m = Regex.Match(s.Trim(), "^(\d{1,2})[/\-. ](\d{1,2})[/\-. ](\d{4})$"), i = Regex.Match(s.Trim(), "^(\d{4})[/\-.:](\d{1,2})[/\-.:](\d{1,2})$")
        Try
            If m.Success Then Return New Date(CInt(m.Groups(3).Value), CInt(m.Groups(2).Value), CInt(m.Groups(1).Value))
            If i.Success Then Return New Date(CInt(i.Groups(1).Value), CInt(i.Groups(2).Value), CInt(i.Groups(3).Value))
        Catch ex As ArgumentOutOfRangeException
        End Try
        Return Nothing
    End Function

    Private Sub Work()
        Dim e As MetaEdit = Nothing
        If _shift.Checked Then
            Dim v(3) As Long, good = True
            For i = 0 To 3
                If _n(i).Value.Trim() <> "" AndAlso (Not Long.TryParse(_n(i).Value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, v(i)) OrElse v(i) > 99999) Then good = False
            Next
            Dim s = (v(0) * 86400 + v(1) * 3600 + v(2) * 60 + v(3)) * CLng(_way.Value)
            Dim first = _files.FirstOrDefault(Function(f) f.Taken.HasValue)
            If Not good Then
                _preview.Text = Lang.T("Γράψε μόνο αριθμούς.", "Numbers only.")
            ElseIf first Is Nothing Then
                _preview.Text = Lang.T("Αυτά τα αρχεία δεν έχουν ημερομηνία για μετατόπιση.", "These files have no date to shift.")
            ElseIf s = 0 Then
                _preview.Text = Lang.T("Μετακινεί κάθε ημερομηνία το ίδιο, π.χ. όταν το ρολόι της κάμερας ήταν λάθος.", "Moves every date by the same amount, e.g. when the camera clock was wrong.")
            Else
                Try
                    _preview.Text = first.Name & vbLf & Fmt.DateTime(first.Taken.Value) & "  →  " & Fmt.DateTime(first.Taken.Value.AddSeconds(s))
                    e = New MetaEdit With {.DateMode = DateAction.Shift, .ShiftSeconds = s}
                Catch ex As ArgumentOutOfRangeException
                    _preview.Text = Lang.T("Αυτή η ημερομηνία δεν υπάρχει.", "That date doesn't exist.")
                End Try
            End If
        Else
            Dim d = ParseDay(_day.Value), m = Regex.Match(_time.Value.Trim(), "^(\d{1,2}):(\d\d)(?::(\d\d))?$"), o = Zones.Read(_zone)
            Dim h = If(m.Success, CInt(m.Groups(1).Value), 99), mi = If(m.Success, CInt(m.Groups(2).Value), 99), se = If(m.Success AndAlso m.Groups(3).Success, CInt(m.Groups(3).Value), 0)
            If d.HasValue AndAlso d.Value.Year >= 1905 AndAlso d.Value.Year < 2100 AndAlso h < 24 AndAlso mi < 60 AndAlso se < 60 Then
                e = New MetaEdit With {.DateMode = DateAction.SetTime, .Time = d.Value.AddSeconds(h * 3600 + mi * 60 + se), .Offset = o}
                _preview.Text = If(_files.Count > 1, Lang.T($"Και τα {_files.Count} αρχεία θα έχουν: ", $"All {_files.Count} files will have: "), "") & Fmt.DateTime(e.Time) & If(o.HasValue, "  (" & Fmt.Offset(o.Value) & ")", "")
            Else
                _preview.Text = Lang.T("Ημερομηνία όπως 24/12/2026 και ώρα όπως 18:30 ή 18:30:15.", "A date like 24/12/2026 and a time like 18:30 or 18:30:15.")
            End If
        End If
        _Edit = e
        _ok.Enabled = e IsNot Nothing
    End Sub
End Class

''' <summary>Author, copyright, title … Only the fields that were touched are written.</summary>
Public Class InfoDialog
    Inherits DialogBase

    Private ReadOnly _touched As New HashSet(Of TextField)
    Private ReadOnly _fields As New Dictionary(Of TextField, Field)
    Private ReadOnly _ok As Btn

    Public Sub New(files As List(Of MediaFile))
        MyBase.New(Lang.T("Στοιχεία", "Info"), 500, 480)
        Dim y = 20
        For Each f As TextField In [Enum].GetValues(Of TextField)()
            Dim tf = f, values = files.Select(Function(m) m.GetText(tf)).Distinct().ToList()
            AddLabel(DetailsView.FieldName(f), 24, y + 9, 156, 22, True, 9)
            Dim b As New Field(If(values.Count > 1, Lang.T("διαφορετικά", "different"), ""), "", f = TextField.Description)
            If values.Count = 1 Then b.Value = values(0).Replace(vbCrLf, vbLf).Replace(vbLf, vbCrLf)
            b.Bounds = New Rectangle(Dip(184), Dip(y), Dip(292), b.Height)
            AddHandler b.Edited, Sub()
                                     _touched.Add(tf)
                                     _ok.Enabled = True
                                 End Sub
            _fields(f) = b
            Body.Controls.Add(b)
            y += If(f = TextField.Description, 94, 46)
        Next
        If files.Count > 1 Then AddLabel(Lang.T("Γράφονται μόνο τα πεδία που αλλάζεις. Για να σβήσεις ένα, γράψε κάτι και άδειασέ το.", "Only the fields you change are written. To clear one, type something and empty it."), 24, y + 2, 452, 36, True, 9)
        AddButton(Lang.T("Άκυρο", "Cancel"), Look.Normal, DialogResult.Cancel)
        _ok = AddButton(Lang.T("Αποθήκευση", "Save"), Look.Primary, DialogResult.OK)
        _ok.Enabled = False
    End Sub

    Public Function Edit() As MetaEdit
        Return New MetaEdit With {.Text = _touched.ToDictionary(Function(t) t, Function(t) _fields(t).Value)}
    End Function
End Class

''' <summary>One tag: its name (when adding) and its value.</summary>
Public Class TagDialog
    Inherits DialogBase

    Public ReadOnly Property TagName As Field
    Public ReadOnly Property TagValue As New Field("", "", True)

    Public Sub New(row As TagRow)
        MyBase.New(If(row Is Nothing, Lang.T("Νέο πεδίο", "New tag"), row.Group & ":" & row.Name), 480, If(row Is Nothing, 330, 240))
        Dim y = 20
        If row Is Nothing Then
            AddLabel(Lang.T("Ομάδα:Όνομα στα αγγλικά, π.χ. IFD0:Software, ExifIFD:UserComment, XMP-dc:Subject", "Group:Name, e.g. IFD0:Software, ExifIFD:UserComment, XMP-dc:Subject"), 24, y, 432, 40, True, 9)
            _TagName = New Field("XMP-dc:Subject", Lang.T("Πεδίο", "Tag")) With {.Bounds = New Rectangle(Dip(24), Dip(y + 44), Dip(432), Dip(36))}
            Body.Controls.Add(_TagName)
            y += 92
        Else
            TagValue.Value = row.Value.Replace(vbCrLf, vbLf).Replace(vbLf, vbCrLf)
        End If
        TagValue.Bounds = New Rectangle(Dip(24), Dip(y), Dip(432), Dip(130))
        Body.Controls.Add(TagValue)
        AddButton(Lang.T("Άκυρο", "Cancel"), Look.Normal, DialogResult.Cancel)
        Dim ok = AddButton(Lang.T("Αποθήκευση", "Save"), Look.Primary, DialogResult.OK)
        If row Is Nothing Then
            ok.Enabled = False
            Dim check = Sub() ok.Enabled = Regex.IsMatch(TagName.Value.Trim(), "^[A-Za-z][\w\-]*:[A-Za-z][\w\-]*$") AndAlso TagValue.Value.Trim() <> ""
            AddHandler TagName.Edited, Sub() check()
            AddHandler TagValue.Edited, Sub() check()
        End If
    End Sub
End Class

''' <summary>Everything the file says, with search, edit, add, delete and export.</summary>
Public Class TagsDialog
    Inherits DialogBase

    Private ReadOnly _file As MediaFile
    Private ReadOnly _reader As MetaReader
    Private ReadOnly _apply As Func(Of MetaEdit, Task(Of String))
    Private _rows As New List(Of TagRow)
    Private ReadOnly _list As New RowList(26)
    Private ReadOnly _search As New Field(Lang.T("Αναζήτηση", "Search"))
    Private ReadOnly _count As Label
    Private ReadOnly _edit, _del, _add, _export As Btn

    ''' <summary>apply writes an edit and returns the path that now holds it, or Nothing.</summary>
    Public Sub New(file As MediaFile, reader As MetaReader, apply As Func(Of MetaEdit, Task(Of String)))
        MyBase.New(Lang.T("Όλα τα πεδία", "All tags") & " · " & file.Name, 820, 620)
        _file = file : _reader = reader : _apply = apply
        FormBorderStyle = FormBorderStyle.Sizable
        MaximizeBox = True
        MinimumSize = New Size(Dip(720), Dip(400))
        _search.Bounds = New Rectangle(Dip(24), Dip(16), Dip(360), Dip(36))
        Body.Controls.Add(_search)
        _count = AddLabel("", 400, 25, 390, 22, True)
        _list.Bounds = New Rectangle(Dip(24), Dip(64), Body.ClientSize.Width - Dip(48), Body.ClientSize.Height - Dip(64))
        _list.Anchor = AnchorStyles.Left Or AnchorStyles.Top Or AnchorStyles.Right Or AnchorStyles.Bottom
        _list.PaintRow = Sub(g, o, r, sel)
                             Dim t = DirectCast(o, TagRow), a = Dip(120), b = Dip(210)
                             Theme.Text(g, t.Group, Theme.F(8.5F), New Rectangle(r.X + Dip(10), r.Y, a - Dip(12), r.Height), Theme.Dim_, LeftText)
                             Theme.Text(g, t.Name, Theme.F(9.5F, True), New Rectangle(r.X + Dip(10) + a, r.Y, b - Dip(10), r.Height), Theme.Ink, LeftText)
                             Theme.Text(g, Regex.Replace(t.Value, "\s+", " "), Theme.F(9.5F), New Rectangle(r.X + Dip(10) + a + b, r.Y, r.Width - a - b - Dip(20), r.Height), Theme.Ink, LeftText)
                         End Sub
        Body.Controls.Add(_list)
        AddHandler _search.Edited, Sub() Filter()
        AddHandler _list.SelectedIndexChanged, Sub() Buttons()
        AddHandler _list.DoubleClick, Sub() If _edit.Enabled Then EditRow()
        AddButton(Lang.T("Κλείσιμο", "Close"), Look.Normal, DialogResult.Cancel)
        _edit = Tool(Lang.T("Αλλαγή", "Edit"), "edit", AddressOf EditRow)
        _del = Tool(Lang.T("Διαγραφή", "Delete"), "trash", AddressOf DeleteRow)
        _add = Tool(Lang.T("Νέο πεδίο", "New tag"), "plus", AddressOf AddRow)
        _export = Tool(Lang.T("Εξαγωγή", "Export"), "export", AddressOf Export)
        Buttons()
    End Sub

    Private _x As Integer = Dip(24)

    Private Function Tool(text As String, icon As String, run As Action) As Btn
        Dim b As New Btn(text, icon) With {.Location = New Point(_x, Dip(12))}
        _x = b.Right + Dip(8)
        AddHandler b.Click, Sub() run()
        Foot.Controls.Add(b)
        Return b
    End Function

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        Await ReloadAsync()
    End Sub

    Private Async Function ReloadAsync() As Task
        Try
            _rows = Await _reader.AllTagsAsync(_file.FullPath)
        Catch ex As Exception
            If Not IsDisposed Then MsgDialog.Fail(Me, Lang.T("Δεν διαβάζεται αυτό το αρχείο", "This file can't be read"), ex.Message)
            Return
        End Try
        If Not IsDisposed Then Filter()
    End Function

    Private Sub Filter()
        Dim keep = TryCast(_list.SelectedItem, TagRow), q = _search.Value.Trim()
        Dim show = _rows.Where(Function(r) q = "" OrElse r.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) OrElse r.Group.Contains(q, StringComparison.CurrentCultureIgnoreCase) OrElse r.Value.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToArray()
        _list.BeginUpdate()
        _list.Items.Clear()
        _list.Items.AddRange(show)
        If keep IsNot Nothing Then _list.SelectedIndex = Array.FindIndex(show, Function(r) r.Group = keep.Group AndAlso r.Name = keep.Name)
        _list.EndUpdate()
        _count.Text = Lang.T($"{show.Length} πεδία", $"{show.Length} tags")
        Buttons()
    End Sub

    Private Sub Buttons()
        Dim r = TryCast(_list.SelectedItem, TagRow)
        Dim can = _file.Format.Writable AndAlso r IsNot Nothing AndAlso Not {"File", "System", "Composite", "ExifTool"}.Contains(r.Group)
        _edit.Enabled = can AndAlso Not r.Value.StartsWith("(Binary data")
        _del.Enabled = can
        _add.Enabled = _file.Format.Writable
        _export.Enabled = _rows.Count > 0
    End Sub

    Private Async Sub Change(tag As String, value As String)
        Enabled = False
        Dim target As String = Nothing
        Try
            target = Await _apply(New MetaEdit With {.Raw = New Dictionary(Of String, String) From {{tag, value}}})
        Finally
            Enabled = True
        End Try
        If target Is Nothing OrElse IsDisposed Then Return
        If target.Equals(_file.FullPath, StringComparison.OrdinalIgnoreCase) Then Await ReloadAsync() Else DialogResult = DialogResult.Cancel
    End Sub

    Private Sub EditRow()
        Dim r = DirectCast(_list.SelectedItem, TagRow)
        Using d As New TagDialog(r)
            If d.ShowDialog(Me) = DialogResult.OK AndAlso d.TagValue.Value.Replace(vbCrLf, vbLf) <> r.Value.Replace(vbCrLf, vbLf) Then Change(r.Group & ":" & r.Name, d.TagValue.Value)
        End Using
    End Sub

    Private Sub AddRow()
        Using d As New TagDialog(Nothing)
            If d.ShowDialog(Me) = DialogResult.OK Then Change(d.TagName.Value.Trim(), d.TagValue.Value)
        End Using
    End Sub

    Private Sub DeleteRow()
        Dim r = DirectCast(_list.SelectedItem, TagRow)
        If MsgDialog.Ask(Me, Lang.T("Διαγραφή πεδίου;", "Delete this tag?"), r.Group & ":" & r.Name, Lang.T("Διαγραφή", "Delete"), True) Then Change(r.Group & ":" & r.Name, "")
    End Sub

    Private Sub Export()
        Using d As New SaveFileDialog With {.Filter = Lang.T("Κείμενο", "Text") & "|*.txt|JSON|*.json", .FileName = Path.GetFileNameWithoutExtension(_file.Name) & "-tags.txt"}
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
            Try
                If d.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) Then
                    Dim o = _rows.GroupBy(Function(r) r.Group).ToDictionary(Function(k) k.Key, Function(k) k.GroupBy(Function(r) r.Name).ToDictionary(Function(n) n.Key, Function(n) n.First().Value))
                    File.WriteAllText(d.FileName, JsonSerializer.Serialize(o, New JsonSerializerOptions With {.WriteIndented = True, .Encoder = Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}))
                Else
                    Dim sb As New StringBuilder(_file.Name & vbCrLf)
                    For Each k In _rows.GroupBy(Function(r) r.Group)
                        sb.AppendLine().AppendLine("[" & k.Key & "]")
                        For Each r In k : sb.AppendLine(r.Name & ": " & r.Value) : Next
                    Next
                    File.WriteAllText(d.FileName, sb.ToString(), New UTF8Encoding(True))
                End If
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                MsgDialog.Fail(Me, Lang.T("Δεν αποθηκεύτηκε", "Not saved"), ex.Message)
            End Try
        End Using
    End Sub
End Class

''' <summary>Finds where photos were taken from a GPX track, by their time.</summary>
Public Class GpxDialog
    Inherits DialogBase

    Private ReadOnly _files As List(Of MediaFile)
    Private ReadOnly _settings As AppSettings
    Private ReadOnly _map As New MapView With {.CanPin = False}
    Private ReadOnly _zone As New Choice, _gap As New Choice
    Private ReadOnly _clock As New Field("0:00:00", Lang.T("Ρολόι κάμερας μπροστά κατά", "Camera clock ahead by"))
    Private ReadOnly _info, _found As Label
    Private ReadOnly _list As New RowList(38)
    Private ReadOnly _ok As Btn
    Private _track As GpxTrack
    Public ReadOnly Property Matches As New List(Of (File As MediaFile, Point As GeoPoint))

    Public Sub New(files As List(Of MediaFile), settings As AppSettings, thumbs As ThumbStore)
        MyBase.New(Lang.T("Τοποθεσίες από διαδρομή GPX", "Locations from a GPX track"), 960, 620)
        _files = files.Where(Function(f) f.Format.Writable AndAlso f.ReadError = "").ToList()
        _settings = settings
        Dim open = New Btn(Lang.T("Επιλογή αρχείου GPX…", "Choose GPX file…"), "route", Look.Primary) With {.Location = New Point(Dip(24), Dip(18))}
        Body.Controls.Add(open)
        _info = AddLabel(Lang.T("Το MetaPin βρίσκει πού ήσουν όταν τραβήχτηκε κάθε φωτογραφία.", "MetaPin finds where you were when each photo was taken."), 24, 62, 360, 40, True, 9)
        Zones.Fill(_zone, Lang.T("Ζώνη ώρας κάμερας: του PC", "Camera time zone: this PC's"))
        _zone.Value = If(settings.CameraOffsetMinutes.HasValue, settings.CameraOffsetMinutes.Value.ToString(CultureInfo.InvariantCulture), "")
        _zone.Bounds = New Rectangle(Dip(24), Dip(108), Dip(360), Dip(36))
        _clock.Bounds = New Rectangle(Dip(24), Dip(152), Dip(360), Dip(36))
        For Each m In {1, 5, 10, 30, 60, 180, 720}
            _gap.Add(m.ToString(CultureInfo.InvariantCulture), Lang.T("Μεγαλύτερο κενό διαδρομής: ", "Largest gap in the track: ") & If(m < 60, m & Lang.T(" λεπτά", " min"), (m \ 60) & Lang.T(If(m = 60, " ώρα", " ώρες"), " h")))
        Next
        _gap.Value = settings.GpxGapMinutes.ToString(CultureInfo.InvariantCulture)
        _gap.Bounds = New Rectangle(Dip(24), Dip(196), Dip(360), Dip(36))
        _found = AddLabel("", 24, 242, 360, 22, False, 9.5F, True)
        _list.Bounds = New Rectangle(Dip(24), Dip(268), Dip(360), Dip(280))
        _list.PaintRow = Sub(g, o, r, sel)
                             Dim f = DirectCast(o, MediaFile), hit = Matches.FirstOrDefault(Function(m) m.File Is f).Point
                             Theme.Text(g, f.Name, Theme.F(9.5F, True), New Rectangle(r.X + Dip(8), r.Y + Dip(2), r.Width - Dip(16), Dip(18)), Theme.Ink, LeftText)
                             Theme.Text(g, If(hit IsNot Nothing, Coords.Format(hit), If(f.Taken Is Nothing, Lang.T("Χωρίς ημερομηνία", "No date"), Lang.T("Εκτός διαδρομής", "Not during the track"))) & If(f.Taken.HasValue, "  ·  " & f.Taken.Value.ToString("d/M HH:mm", CultureInfo.InvariantCulture), ""),
                                        Theme.F(8.5F), New Rectangle(r.X + Dip(8), r.Y + Dip(19), r.Width - Dip(16), Dip(16)), If(hit IsNot Nothing, Theme.Accent, Theme.Dim_), LeftText)
                         End Sub
        _map.Thumbs = thumbs
        _map.UseStyle(settings.MapStyle)
        _map.Bounds = New Rectangle(Dip(404), Dip(18), Dip(532), Dip(530))
        _map.Go(New GeoPoint(settings.MapLat, settings.MapLon), CInt(settings.MapZoom))
        Body.Controls.AddRange({_zone, _clock, _gap, _list, _map})
        AddHandler open.Click, Sub()
                                   Using d As New OpenFileDialog With {.Filter = "GPX|*.gpx"}
                                       If d.ShowDialog(Me) = DialogResult.OK Then LoadTrack(d.FileName)
                                   End Using
                               End Sub
        AddHandler _zone.Changed, Sub() Match()
        AddHandler _gap.Changed, Sub() Match()
        AddHandler _clock.Edited, Sub() Match()
        AddHandler thumbs.Ready, AddressOf Repaint
        AddHandler _list.SelectedIndexChanged, Sub()
                                                   Dim f = TryCast(_list.SelectedItem, MediaFile), hit = Matches.FirstOrDefault(Function(m) m.File Is f).Point
                                                   If hit IsNot Nothing Then _map.Reveal(hit)
                                               End Sub
        AllowDrop = True
        AddHandler DragEnter, Sub(s, e) If GpxOf(e) IsNot Nothing Then e.Effect = DragDropEffects.Copy
        AddHandler DragDrop, Sub(s, e) LoadTrack(GpxOf(e))
        AddButton(Lang.T("Άκυρο", "Cancel"), Look.Normal, DialogResult.Cancel)
        _ok = AddButton(Lang.T("Αποθήκευση τοποθεσιών", "Save locations"), Look.Primary, DialogResult.OK)
        Match()
    End Sub

    Private Shared Function GpxOf(e As DragEventArgs) As String
        Return TryCast(e.Data.GetData(DataFormats.FileDrop), String())?.FirstOrDefault(Function(x) x.EndsWith(".gpx", StringComparison.OrdinalIgnoreCase))
    End Function

    Private Sub Repaint(sender As Object, e As EventArgs)
        _map.Invalidate()
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing AndAlso _map.Thumbs IsNot Nothing Then RemoveHandler _map.Thumbs.Ready, AddressOf Repaint
        MyBase.Dispose(disposing)
    End Sub

    Public Sub LoadTrack(file As String)
        Try
            Dim t = GpxTrack.Load(file)
            If t.Points.Count = 0 Then Throw New FormatException()
            _track = t
            _info.Text = If(t.Name <> "", t.Name & "  ·  ", "") & Lang.T($"{t.Points.Count} σημεία", $"{t.Points.Count} points") & vbLf & Fmt.DateTime(t.Points(0).Time.ToLocalTime()) & " – " & Fmt.DateTime(t.Points(t.Points.Count - 1).Time.ToLocalTime())
            _map.Track = t
            _map.Fit(t.Points.Select(Function(p) New GeoPoint(p.Lat, p.Lon)))
            Match()
        Catch ex As Exception When TypeOf ex Is FormatException OrElse TypeOf ex Is Xml.XmlException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            MsgDialog.Fail(Me, Lang.T("Αυτό δεν είναι διαδρομή GPX με ώρες", "That isn't a GPX track with times"), Path.GetFileName(file))
        End Try
    End Sub

    Private Function ClockSeconds() As Long?
        Dim s = _clock.Value.Trim().Replace("−", "-")
        If s = "" Then Return 0
        Dim m = Regex.Match(s, "^([+\-]?)(\d{1,4}):(\d\d)(?::(\d\d))?$")
        If Not m.Success Then Return Nothing
        Dim v = CLng(m.Groups(2).Value) * 3600 + CLng(m.Groups(3).Value) * 60 + If(m.Groups(4).Success, CLng(m.Groups(4).Value), 0)
        Return If(m.Groups(1).Value = "-", -v, v)
    End Function

    Private Sub Match()
        Matches.Clear()
        Dim clock = ClockSeconds(), zone = Zones.Read(_zone)
        _settings.CameraOffsetMinutes = If(zone.HasValue, CInt(zone.Value.TotalMinutes), CType(Nothing, Integer?))
        _settings.GpxGapMinutes = Integer.Parse(_gap.Value, CultureInfo.InvariantCulture)
        If _track IsNot Nothing AndAlso clock.HasValue Then
            For Each f In _files.Where(Function(x) x.Taken.HasValue)
                Dim o = If(f.Offset, If(zone, TimeZoneInfo.Local.GetUtcOffset(f.Taken.Value)))
                Dim p = _track.Locate(DateTime.SpecifyKind(f.Taken.Value - o, DateTimeKind.Utc).AddSeconds(-clock.Value), _settings.GpxGapMinutes * 60)
                If p IsNot Nothing Then Matches.Add((f, p))
            Next
        End If
        Dim top = _list.TopIndex
        _list.BeginUpdate()
        _list.Items.Clear()
        _list.Items.AddRange(_files.ToArray())
        If top > 0 AndAlso top < _files.Count Then _list.TopIndex = top
        _list.EndUpdate()
        _found.Text = If(Not clock.HasValue, Lang.T("Ρολόι κάμερας: γράψε π.χ. 1:05:30 ή -0:02", "Camera clock: type e.g. 1:05:30 or -0:02"),
                      If(_track Is Nothing, Lang.Files(_files.Count), Lang.T($"Ταίριαξαν {Matches.Count} από {_files.Count}", $"{Matches.Count} of {_files.Count} matched")))
        ' shown where they would go, not where they are now
        _map.SetFiles(Matches.Select(Function(m) New MediaFile(m.File.FullPath, m.File.Format) With {.Point = m.Point}))
        If _ok IsNot Nothing Then _ok.Enabled = Matches.Count > 0
    End Sub
End Class

''' <summary>Every change, newest first, with undo.</summary>
Public Class HistoryDialog
    Inherits DialogBase

    Private ReadOnly _history As History
    Private ReadOnly _undo As Func(Of HistoryEntry, Task)
    Private ReadOnly _list As New RowList(48)
    Private ReadOnly _btn, _folder, _clear As Btn
    Private ReadOnly _used As Label

    Public Sub New(history As History, undo As Func(Of HistoryEntry, Task))
        MyBase.New(Lang.T("Ιστορικό", "History"), 640, 560)
        _history = history : _undo = undo
        _used = AddLabel("", 24, 16, 592, 40, True, 9)
        _list.Bounds = New Rectangle(Dip(24), Dip(60), Dip(592), Dip(436))
        _list.PaintRow = Sub(g, o, r, sel)
                             Dim e = DirectCast(o, HistoryEntry)
                             Dim when_ = e.Time.ToString("d MMM, HH:mm", Lang.Culture), w = TextWidth(when_, Theme.F(8.5F)) + Dip(6)
                             Theme.Text(g, Path.GetFileName(e.File), Theme.F(9.5F, True), New Rectangle(r.X + Dip(12), r.Y + Dip(5), r.Width - Dip(24) - w, Dip(19)), If(e.Undone, Theme.Dim_, Theme.Ink), LeftText)
                             Theme.Text(g, when_, Theme.F(8.5F), New Rectangle(r.Right - Dip(12) - w, r.Y + Dip(5), w, Dip(19)), Theme.Dim_, RightText)
                             Dim t = Describe(e) & If(e.Copy, "  ·  " & Lang.T("ως αντίγραφο", "saved as a copy"), "") & If(e.Undone, "  ·  " & Lang.T("αναιρέθηκε", "undone"), "")
                             Theme.Text(g, t, Theme.F(8.5F), New Rectangle(r.X + Dip(12), r.Y + Dip(25), r.Width - Dip(24), Dip(18)), Theme.Dim_, LeftText)
                         End Sub
        Body.Controls.Add(_list)
        AddButton(Lang.T("Κλείσιμο", "Close"), Look.Normal, DialogResult.Cancel)
        _btn = AddTool(Lang.T("Αναίρεση", "Undo"), "undo", 24)
        _folder = AddTool(Lang.T("Φάκελος", "Folder"), "folder", 0)
        _clear = AddTool(Lang.T("Καθαρισμός", "Clear"), "trash", 0)
        AddHandler _btn.Click, AddressOf UndoClicked
        AddHandler _folder.Click, Sub() Explorer.Reveal(DirectCast(_list.SelectedItem, HistoryEntry).File)
        AddHandler _clear.Click, Sub()
                                     If Not MsgDialog.Ask(Me, Lang.T("Καθαρισμός ιστορικού;", "Clear the history?"), Lang.T("Σβήνει τη λίστα και όλα τα αντίγραφα ασφαλείας. Τα αρχεία σου μένουν όπως είναι τώρα.", "Removes the list and all backups. Your files stay as they are now."), Lang.T("Καθαρισμός", "Clear"), True) Then Return
                                     _history.Clear()
                                     Fill()
                                 End Sub
        AddHandler _list.SelectedIndexChanged, Sub() Buttons()
        Fill()
    End Sub

    Private _at As Integer

    Private Function AddTool(text As String, icon As String, x As Integer) As Btn
        If x > 0 Then _at = Dip(x)
        Dim b As New Btn(text, icon) With {.Location = New Point(_at, Dip(12))}
        _at = b.Right + Dip(8)
        Foot.Controls.Add(b)
        Return b
    End Function

    Public Shared Function Describe(e As HistoryEntry) As String
        Dim n = ""
        Select Case e.Action
            Case "GPS" : n = Lang.T("Ορίστηκε τοποθεσία", "Location set")
            Case "NOGPS" : n = Lang.T("Αφαιρέθηκε η τοποθεσία", "Location removed")
            Case "DATE" : n = Lang.T("Άλλαξε η ημερομηνία", "Date changed")
            Case "TEXT" : n = Lang.T("Άλλαξαν τα στοιχεία", "Info changed")
            Case "STRIP" : n = Lang.T("Αφαιρέθηκαν όλα τα μεταδεδομένα", "All metadata removed")
            Case Else : n = Lang.T("Άλλαξε πεδίο", "Tag changed")
        End Select
        Return n & If(e.Detail <> "", ": " & e.Detail, "")
    End Function

    Private Sub Fill()
        Dim all = _history.All()
        _list.Items.Clear()
        _list.Items.AddRange(all.ToArray())
        _used.Text = If(all.Count = 0, Lang.T("Καμία αλλαγή ακόμη. Κάθε αλλαγή γράφεται εδώ και αναιρείται.", "No changes yet. Every change is listed here and can be undone."),
                     Lang.T("Τα αντίγραφα ασφαλείας πιάνουν ", "Backups use ") & Fmt.Size(_history.BackupBytes()) & ". " & Lang.T("Αν ένα αρχείο άλλαξε πολλές φορές, αναιρείται πρώτα η πιο πρόσφατη αλλαγή.", "If a file was changed several times, the newest change is undone first."))
        If all.Count > 0 Then _list.SelectedIndex = 0
        Buttons()
    End Sub

    Private Sub Buttons()
        Dim e = TryCast(_list.SelectedItem, HistoryEntry)
        _btn.Enabled = e IsNot Nothing AndAlso _history.CanUndo(e)
        _folder.Enabled = e IsNot Nothing AndAlso File.Exists(e.File)
        _clear.Enabled = _list.Items.Count > 0
    End Sub

    Private Async Sub UndoClicked(sender As Object, a As EventArgs)
        Dim i = _list.SelectedIndex
        _btn.Enabled = False
        Await _undo(DirectCast(_list.SelectedItem, HistoryEntry))
        If IsDisposed Then Return
        Fill()
        If i < _list.Items.Count Then _list.SelectedIndex = i
    End Sub
End Class

Public Module Explorer
    Public Sub Reveal(file As String)
        Try
            Process.Start(New ProcessStartInfo("explorer.exe", "/select,""" & file & """"))?.Dispose()
        Catch ex As Exception
            Log.Write("Could not open the folder", ex)
        End Try
    End Sub

    Public Sub Open(url As String)
        Try
            Process.Start(New ProcessStartInfo(url) With {.UseShellExecute = True})?.Dispose()
        Catch ex As Exception
            Log.Write("Could not open a link", ex)
        End Try
    End Sub
End Module

''' <summary>Copies without location (or without anything) for sharing.</summary>
Public Class CleanDialog
    Inherits DialogBase

    Private ReadOnly _what As New Choice
    Private ReadOnly _folder As New Field("", Lang.T("Φάκελος", "Folder"))

    Public Sub New(count As Integer, folder As String)
        MyBase.New(Lang.T("Καθαρά αντίγραφα", "Clean copies"), 500, 270)
        AddLabel(Lang.T("Τα αρχεία σου μένουν όπως είναι. Το αντίγραφο που θα στείλεις δεν θα έχει:", "Your files stay as they are. The copy you share leaves out:"), 24, 20, 452, 40, True)
        _what.Add("gps", Lang.T("Μόνο την τοποθεσία", "The location only"))
        _what.Add("all", Lang.T("Κανένα μεταδεδομένο (και ημερομηνία, κάμερα, δημιουργό…)", "All metadata (date, camera, author… too)"))
        _what.Value = "gps"
        _what.Bounds = New Rectangle(Dip(24), Dip(66), Dip(452), Dip(36))
        Dim browse As New Btn("", "folder") With {.Bounds = New Rectangle(Dip(436), Dip(114), Dip(40), Dip(36))}
        _folder.Bounds = New Rectangle(Dip(24), Dip(114), Dip(404), Dip(36))
        _folder.Value = folder
        AddHandler browse.Click, Sub()
                                     Using d As New FolderBrowserDialog With {.InitialDirectory = _folder.Value}
                                         If d.ShowDialog(Me) = DialogResult.OK Then _folder.Value = d.SelectedPath
                                     End Using
                                 End Sub
        Body.Controls.AddRange({_what, _folder, browse})
        AddButton(Lang.T("Άκυρο", "Cancel"), Look.Normal, DialogResult.Cancel)
        AddButton(Lang.T($"Δημιουργία ({count})", $"Create ({count})"), Look.Primary, DialogResult.OK)
    End Sub

    Public ReadOnly Property Everything As Boolean
        Get
            Return _what.Value = "all"
        End Get
    End Property

    Public ReadOnly Property Folder As String
        Get
            Return _folder.Value.Trim()
        End Get
    End Property
End Class

Public Class SettingsDialog
    Inherits DialogBase

    Private ReadOnly _s As AppSettings
    Private ReadOnly _lang, _theme, _backup, _max, _days, _alt, _news As New Choice

    Public Sub New(s As AppSettings, history As History)
        MyBase.New(Lang.T("Ρυθμίσεις", "Settings"), 520, 570)
        _s = s
        Dim y = 20
        Dim row = Sub(name As String, c As Choice, value As String, options As (String, String)())
                      AddLabel(name, 24, y + 8, 220, 22)
                      For Each o In options : c.Add(o.Item1, o.Item2) : Next
                      c.Value = value
                      c.Bounds = New Rectangle(Dip(250), Dip(y), Dip(246), Dip(36))
                      Body.Controls.Add(c)
                      y += 46
                  End Sub
        Dim onOff = {("1", Lang.T("Ναι", "Yes")), ("0", Lang.T("Όχι", "No"))}
        row(Lang.T("Γλώσσα", "Language"), _lang, s.Language, {("", Lang.T("Όπως τα Windows", "Same as Windows")), ("el", "Ελληνικά"), ("en", "English")})
        row(Lang.T("Εμφάνιση", "Look"), _theme, s.Theme, {("", Lang.T("Όπως τα Windows", "Same as Windows")), ("dark", Lang.T("Σκούρα", "Dark")), ("light", Lang.T("Ανοιχτή", "Light"))})
        row(Lang.T("Υψόμετρο μαζί με την καρφίτσα", "Altitude along with the pin"), _alt, If(s.AutoAltitude, "1", "0"), onOff)
        row(Lang.T("Αντίγραφο πριν από κάθε αλλαγή", "Backup before each change"), _backup, If(s.Backups, "1", "0"), onOff)
        row(Lang.T("Μεγαλύτερο αρχείο για αντίγραφο", "Largest file to back up"), _max, s.BackupMaxMb.ToString(CultureInfo.InvariantCulture), {("100", "100 MB"), ("500", "500 MB"), ("2000", "2 GB"), ("0", Lang.T("Χωρίς όριο", "No limit"))})
        row(Lang.T("Διατήρηση αντιγράφων", "Keep backups for"), _days, s.BackupDays.ToString(CultureInfo.InvariantCulture), {("7", Lang.T("7 ημέρες", "7 days")), ("30", Lang.T("30 ημέρες", "30 days")), ("180", Lang.T("6 μήνες", "6 months")), ("0", Lang.T("Για πάντα", "For ever"))})
        row(Lang.T("Έλεγχος για νέα έκδοση", "Look for updates"), _news, If(s.CheckUpdates, "1", "0"), onOff)
        Dim used = AddLabel("", 24, y + 8, 250, 22, True)
        Dim del As New Btn(Lang.T("Διαγραφή αντιγράφων", "Delete backups"), "trash")
        del.Location = New Point(Dip(496) - del.Width, Dip(y))
        Dim show = Sub()
                       Dim n = history.BackupBytes()
                       used.Text = Lang.T("Τα αντίγραφα πιάνουν ", "Backups use ") & Fmt.Size(n)
                       del.Enabled = n > 0
                   End Sub
        show()
        AddHandler del.Click, Sub()
                                  If Not MsgDialog.Ask(Me, Lang.T("Διαγραφή όλων των αντιγράφων;", "Delete all backups?"), Lang.T("Οι αλλαγές που έγιναν ως τώρα δεν θα αναιρούνται πια.", "Changes made so far can no longer be undone."), Lang.T("Διαγραφή", "Delete"), True) Then Return
                                  history.DeleteBackups()
                                  show()
                              End Sub
        Body.Controls.Add(del)
        y += 46
        AddLabel("MetaPin " & GetType(SettingsDialog).Assembly.GetName().Version.ToString(3), 24, y + 8, 200, 24, False, 9.5F, True)
        Dim check As New Btn(Lang.T("Έλεγχος τώρα", "Check now"), "export") With {.DialogResult = DialogResult.Retry}
        check.Location = New Point(Dip(496) - check.Width, Dip(y))
        Body.Controls.Add(check)
        y += 44
        AddLabel(Lang.T("Χάρτες © OpenStreetMap, OpenTopoMap, Esri. Αναζήτηση: Nominatim. Υψόμετρο: Open-Meteo. Μεταδεδομένα: ExifTool του Phil Harvey.",
                        "Maps © OpenStreetMap, OpenTopoMap, Esri. Search: Nominatim. Altitude: Open-Meteo. Metadata: ExifTool by Phil Harvey."), 24, y, 472, 50, True, 8.5F)
        AddButton(Lang.T("Άκυρο", "Cancel"), Look.Normal, DialogResult.Cancel)
        AddButton("OK", Look.Primary, DialogResult.OK)
    End Sub

    ''' <summary>Stores the choices; True when the window has to be built again.</summary>
    Public Function Store() As Boolean
        Dim again = _s.Language <> _lang.Value OrElse _s.Theme <> _theme.Value
        _s.Language = _lang.Value
        _s.Theme = _theme.Value
        _s.AutoAltitude = _alt.Value = "1"
        _s.CheckUpdates = _news.Value = "1"
        _s.Backups = _backup.Value = "1"
        _s.BackupMaxMb = Integer.Parse(_max.Value, CultureInfo.InvariantCulture)
        _s.BackupDays = Integer.Parse(_days.Value, CultureInfo.InvariantCulture)
        _s.Save()
        Return again
    End Function
End Class
