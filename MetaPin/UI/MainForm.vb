Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Text.Json
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>The line at the bottom: what happened, progress, and one button (Undo or Cancel).</summary>
Public Class StatusLine
    Inherits Panel

    Private ReadOnly _action As New Btn("", Nothing) With {.Visible = False}
    Private _text As String = "", _fraction As Double = -1
    Private _run As Action

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        BackColor = Theme.Panel
        Height = Dip(40)
        _action.Height = Dip(28)
        _action.TabStop = False
        Controls.Add(_action)
        AddHandler _action.Click, Sub() _run?.Invoke()
    End Sub

    Public ReadOnly Property Message As String
        Get
            Return _text
        End Get
    End Property

    ''' <summary>fraction: 0..1, or -1 for no bar.</summary>
    Public Sub Say(text As String, Optional fraction As Double = -1, Optional action As String = "", Optional run As Action = Nothing, Optional icon As String = Nothing)
        _text = text
        _fraction = fraction
        _run = run
        _action.Visible = action <> ""
        If action <> "" AndAlso _action.Text <> action Then
            _action.Text = action
            _action.IconName = icon
            _action.Fit()
        End If
        PerformLayout()
        Invalidate()
    End Sub

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        MyBase.OnLayout(e)
        Dim bar = If(_fraction >= 0, Dip(190), 0)
        Dim x = Dip(18) + TextWidth(_text, Theme.F(9.5F)) + Dip(16) + bar
        _action.Location = New Point(Math.Min(x, Math.Max(0, Width - _action.Width - Dip(12))), (Height - _action.Height) \ 2)
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        Using p As New Pen(Theme.Line)
            g.DrawLine(p, 0, 0, Width, 0)
        End Using
        Dim room = Width - Dip(30) - If(_action.Visible, _action.Width + Dip(12), 0) - If(_fraction >= 0, Dip(190), 0)
        Theme.Text(g, _text, Theme.F(9.5F), New Rectangle(Dip(18), 0, room, Height), Theme.Ink, LeftText)
        If _fraction >= 0 Then
            Dim r = New Rectangle(Dip(18) + Math.Min(room, TextWidth(_text, Theme.F(9.5F))) + Dip(16), (Height - Dip(6)) \ 2, Dip(170), Dip(6))
            Theme.Fill(g, r, Dip(3), Theme.Hover)
            Theme.Fill(g, New Rectangle(r.X, r.Y, CInt(r.Width * Math.Clamp(_fraction, 0, 1)), r.Height), Dip(3), Theme.Accent)
        End If
    End Sub
End Class

Public Class MainForm
    Inherits Form

    <DllImport("shlwapi.dll", CharSet:=CharSet.Unicode)>
    Private Shared Function StrCmpLogicalW(a As String, b As String) As Integer
    End Function

    Private ReadOnly _settings As AppSettings
    Private ReadOnly _readTool As New ExifTool, _writeTool As New ExifTool
    Private ReadOnly _reader As MetaReader
    Private ReadOnly _editor As Editor
    Private ReadOnly _history As New History
    Private ReadOnly _thumbs As ThumbStore
    Private ReadOnly _files As New List(Of MediaFile)

    Private ReadOnly _top As New Panel, _left As New Panel, _leftHead As New Panel, _mapHead As New Panel, _center As New Panel, _edge As New Panel
    Private ReadOnly _grid As New FileGrid
    Private ReadOnly _map As New MapView
    Private ReadOnly _details As New DetailsView
    Private ReadOnly _status As New StatusLine
    Private ReadOnly _open As New Btn(Lang.T("Άνοιγμα αρχείων", "Open files"), "plus", Look.Primary)
    Private ReadOnly _folder As New Btn(Lang.T("Φάκελος", "Folder"), "folder")
    Private ReadOnly _gpx As New Btn(Lang.T("Διαδρομή GPX", "GPX track"), "route")
    Private ReadOnly _hist As New Btn(Lang.T("Ιστορικό", "History"), "clock")
    Private ReadOnly _gear As New Btn(Lang.T("Ρυθμίσεις", "Settings"), "gear")
    Private ReadOnly _kind As New Choice, _where As New Choice, _style As New Choice
    Private ReadOnly _search As New Field(Lang.T("Μέρος ή συντεταγμένες", "Place or coordinates"))
    Private ReadOnly _tips As New ToolTip

    ' the new location, before it is saved
    Private _draft As GeoPoint
    Private _moved As Boolean, _altTyped As Boolean, _dirTyped As Boolean, _altAuto As Boolean
    Private _copied As GeoPoint
    Private _lookup As New CancellationTokenSource
    Private _work As CancellationTokenSource
    Private _busy As Boolean
    Private _undo As New List(Of Long)
    ''' <summary>The language or the look changed: the window is opened again.</summary>
    Public Property Rebuild As Boolean

    Public Sub New(settings As AppSettings)
        _settings = settings
        _reader = New MetaReader(_readTool)
        _editor = New Editor(_writeTool, _history)
        AutoScaleMode = AutoScaleMode.None
        Text = "MetaPin"
        Icon = Theme.AppIcon()
        Font = Theme.F(9.5F)
        BackColor = Theme.Back
        ForeColor = Theme.Ink
        KeyPreview = True
        AllowDrop = True
        MinimumSize = New Size(Dip(1000), Dip(620))
        Dim wa = Screen.PrimaryScreen.WorkingArea
        Size = New Size(Math.Min(wa.Width, If(settings.WindowW > 0, settings.WindowW, Dip(1360))), Math.Min(wa.Height, If(settings.WindowH > 0, settings.WindowH, Dip(840))))
        StartPosition = FormStartPosition.CenterScreen
        If settings.Maximized Then WindowState = FormWindowState.Maximized
        Dim h = Handle                  ' the thumbnails need it
        _thumbs = New ThumbStore(Me, _reader)
        Build()
        FilesChanged()
        SelectionChanged()
        Task.Run(Sub()
                     TileStore.Trim()
                     Try
                         _history.CleanUp(_settings.BackupDays)
                     Catch ex As Exception
                         Log.Write("Could not tidy the backups", ex)
                     End Try
                 End Sub)
    End Sub

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        Theme.TitleBar(Me)
    End Sub

    Private Sub Build()
        SuspendLayout()
        _top.Dock = DockStyle.Top : _top.Height = Dip(60) : _top.BackColor = Theme.Panel
        Dim logo As New PictureBox With {.Image = Theme.Logo(Dip(36)), .Bounds = New Rectangle(Dip(16), Dip(12), Dip(36), Dip(36))}
        Dim name As New Label With {.Text = "MetaPin", .Font = Theme.F(15, True), .ForeColor = Theme.Ink, .Bounds = New Rectangle(Dip(58), Dip(10), Dip(110), Dip(38)), .TextAlign = ContentAlignment.MiddleLeft}
        _top.Controls.AddRange({logo, name, _open, _folder, _gpx, _hist, _gear})
        _open.Location = New Point(Dip(180), Dip(12))
        _folder.Location = New Point(_open.Right + Dip(8), Dip(12))
        _gpx.Location = New Point(_folder.Right + Dip(8), Dip(12))
        AddHandler _top.Resize, Sub()
                                    _gear.Location = New Point(_top.Width - _gear.Width - Dip(16), Dip(12))
                                    _hist.Location = New Point(_gear.Left - _hist.Width - Dip(8), Dip(12))
                                End Sub

        _left.Dock = DockStyle.Left : _left.BackColor = Theme.Panel
        _left.Width = Math.Clamp(If(_settings.ListWidth > 0, _settings.ListWidth, Dip(300)), Dip(200), Dip(640))
        _leftHead.Dock = DockStyle.Top : _leftHead.Height = Dip(48) : _leftHead.BackColor = Theme.Panel
        _kind.Add("all", Lang.T("Όλα", "All")) : _kind.Add("photo", Lang.T("Φωτογραφίες", "Photos")) : _kind.Add("video", Lang.T("Βίντεο", "Videos"))
        _where.Add("all", Lang.T("Κάθε τοποθεσία", "Any location")) : _where.Add("with", Lang.T("Με τοποθεσία", "With location")) : _where.Add("without", Lang.T("Χωρίς τοποθεσία", "No location"))
        _kind.Value = "all" : _where.Value = "all"
        _leftHead.Controls.AddRange({_kind, _where})
        AddHandler _leftHead.Resize, Sub()
                                         Dim w = (_leftHead.Width - Dip(26)) * 45 \ 100
                                         _kind.SetBounds(Dip(10), Dip(8), w, Dip(34))
                                         _where.SetBounds(Dip(16) + w, Dip(8), _leftHead.Width - Dip(26) - w, Dip(34))
                                     End Sub
        _grid.Dock = DockStyle.Fill
        _grid.Thumbs = _thumbs
        _left.Controls.Add(_grid)
        _left.Controls.Add(_leftHead)
        ' the border between list and map can be dragged
        _edge.Dock = DockStyle.Left : _edge.Width = Dip(5) : _edge.BackColor = Theme.Line : _edge.Cursor = Cursors.VSplit
        AddHandler _edge.MouseMove, Sub(s, e)
                                        If e.Button = MouseButtons.Left Then _left.Width = Math.Clamp(_left.Width + e.X, Dip(200), Math.Max(Dip(200), ClientSize.Width - _details.Width - Dip(330)))
                                    End Sub

        _details.Dock = DockStyle.Right : _details.Width = Dip(348)
        _details.Thumbs = _thumbs
        _details.HowButton.Value = If(_settings.SaveAsCopy, "yes", "no")

        _mapHead.Dock = DockStyle.Top : _mapHead.Height = Dip(48) : _mapHead.BackColor = Theme.Panel
        _style.Add("street", Lang.T("Χάρτης", "Map")) : _style.Add("satellite", Lang.T("Δορυφόρος", "Satellite")) : _style.Add("topo", Lang.T("Ανάγλυφο", "Terrain"))
        _style.Value = _settings.MapStyle
        _mapHead.Controls.AddRange({_search, _style})
        AddHandler _mapHead.Resize, Sub()
                                        Dim w = Dip(126)
                                        _search.SetBounds(Dip(10), Dip(7), _mapHead.Width - w - Dip(28), Dip(35))
                                        _style.SetBounds(_mapHead.Width - w - Dip(10), Dip(7), w, Dip(35))
                                    End Sub
        _map.Dock = DockStyle.Fill
        _map.Thumbs = _thumbs
        _center.Dock = DockStyle.Fill
        _center.Controls.Add(_map)
        _center.Controls.Add(_mapHead)
        _status.Dock = DockStyle.Bottom

        Controls.Add(_center)
        Controls.Add(_edge)
        Controls.Add(_left)
        Controls.Add(_details)
        Controls.Add(_status)
        Controls.Add(_top)
        ResumeLayout(True)
        _map.UseStyle(_settings.MapStyle)
        _map.Go(New GeoPoint(_settings.MapLat, _settings.MapLon), CInt(_settings.MapZoom))

        AddHandler _open.Click, Sub() OpenFiles()
        AddHandler _folder.Click, Sub() OpenFolder()
        AddHandler _gpx.Click, Sub() OpenGpx(Nothing)
        AddHandler _hist.Click, Sub() OpenHistory()
        AddHandler _gear.Click, Sub() OpenSettings()
        AddHandler _kind.Changed, Sub() FilesChanged()
        AddHandler _where.Changed, Sub() FilesChanged()
        AddHandler _style.Changed, Sub()
                                       _settings.MapStyle = _style.Value
                                       _map.UseStyle(_style.Value)
                                   End Sub
        AddHandler _search.Entered, Sub() Search()
        AddHandler _thumbs.Ready, Sub()
                                      _grid.Invalidate()
                                      _map.Invalidate()
                                      _details.RefreshPicture()
                                  End Sub
        AddHandler _grid.SelectionChanged, Sub() SelectionChanged()
        AddHandler _grid.ItemOpened, Sub() If _grid.Selected().Count = 1 Then ShowTags()
        AddHandler _grid.RemoveWanted, Sub() RemoveFromList()
        AddHandler _grid.MenuWanted, Sub() GridMenu()
        AddHandler _map.PinPlaced, Sub(s, e) PlacePin(e.Point, False)
        AddHandler _map.MarkerClicked, Sub(s, e)
                                           Dim files = e.Files
                                           If e.Add Then files = files.Concat(_grid.Selected()).Distinct().ToList()
                                           If files.Any(Function(f) Not _grid.Items.Contains(f)) Then _kind.Value = "all" : _where.Value = "all" : FilesChanged()
                                           _grid.SelectFiles(files)
                                       End Sub
        AddHandler _map.FilesDropped, Sub(s, e) DropOnMap(e.Point, e.Files)
        AddHandler _map.MenuWanted, Sub(s, e) MapMenu(e.Point)
        AddHandler _details.Command, Sub(id) RunCommand(id)
        AddHandler _details.SaveButton.Click, Sub() SaveLocation()
        AddHandler _details.HowButton.Changed, Sub() _settings.SaveAsCopy = _details.HowButton.Value = "yes"
        AddHandler _details.Place.Entered, Sub() ReadPlace()
        AddHandler _details.Place.Box.Leave, Sub() If _details.Place.Value.Trim() <> If(_draft Is Nothing, "", Coords.Format(_draft)) Then ReadPlace()
        AddHandler _details.Place.Edited, Sub() ShowDraftState()
        AddHandler _details.Altitude.Edited, Sub()
                                                 _altTyped = True : _altAuto = False
                                                 ShowDraftState()
                                             End Sub
        AddHandler _details.Direction.Edited, Sub()
                                                  _dirTyped = True
                                                  ShowDraftState()
                                              End Sub
        AddHandler _details.Altitude.Entered, Sub() SaveLocation()
        AddHandler _details.Direction.Entered, Sub() SaveLocation()
        AddHandler DragEnter, Sub(s, e) If e.Data.GetDataPresent(DataFormats.FileDrop) Then e.Effect = DragDropEffects.Copy
        AddHandler DragDrop, Sub(s, e) AddPaths(TryCast(e.Data.GetData(DataFormats.FileDrop), String()))
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If _busy AndAlso _work IsNot Nothing AndAlso e.CloseReason = CloseReason.UserClosing Then
            ' a file is being written: stop after it, then the user can close
            _work.Cancel()
            e.Cancel = True
            _status.Say(Lang.T("Ολοκληρώνεται το τελευταίο αρχείο…", "Finishing the last file…"))
            Return
        End If
        _settings.Maximized = WindowState = FormWindowState.Maximized
        Dim b = If(WindowState = FormWindowState.Normal, Size, RestoreBounds.Size)
        If b.Width > 100 Then _settings.WindowW = b.Width : _settings.WindowH = b.Height
        _settings.ListWidth = _left.Width
        Dim c = _map.Center
        _settings.MapLat = c.Lat : _settings.MapLon = c.Lon : _settings.MapZoom = _map.Zoom
        _settings.Save()
        MyBase.OnFormClosing(e)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            _lookup.Cancel()
            _thumbs?.Dispose()
            _readTool.Dispose()
            _writeTool.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        _grid.Focus()
        If Program.SelfTest IsNot Nothing Then Return
        Updater.RemoveOld()
        If _settings.CheckUpdates AndAlso Not Rebuilt Then CheckForUpdate(False)
    End Sub

    ''' <summary>Offers a newer version. When the user asked, also says that there is none.</summary>
    Private Async Sub CheckForUpdate(asked As Boolean)
        Dim info As UpdateInfo = Nothing
        If asked Then _status.Say(Lang.T("Έλεγχος για νέα έκδοση…", "Looking for a new version…"))
        Try
            info = Await Updater.CheckAsync()
        Catch ex As Exception
            Log.Write("Update check: " & ex.Message)       ' at start, no connection is not worth a message
            If asked AndAlso Not IsDisposed Then _status.Say(Lang.T("Δεν έγινε έλεγχος (θέλει ίντερνετ)", "Couldn't check (internet needed)"))
            Return
        End Try
        If IsDisposed OrElse Not Visible Then Return
        If info Is Nothing Then
            If asked Then _status.Say(Lang.T("Έχεις την τελευταία έκδοση: ", "You have the latest version: ") & Updater.Current().ToString(3))
            Return
        End If
        If asked Then _status.Say("")
        If Not MsgDialog.Ask(Me, Lang.T("Νέα έκδοση ", "New version ") & info.Version.ToString(3), If(info.Notes <> "", info.Notes, Lang.T("Διορθώσεις και βελτιώσεις.", "Fixes and improvements.")), Lang.T("Ενημέρωση", "Update")) Then Return
        If _busy Then Return
        SetBusy(True)
        _status.Say(Lang.T("Λήψη ενημέρωσης…", "Downloading the update…"))
        Try
            Await Updater.DownloadAsync(info)
        Catch ex As Exception
            Fail(ex)
            Return
        End Try
        SetBusy(False)
        If Not IsDisposed Then Close()
    End Sub

    ''' <summary>The window was opened again after a change of language or look.</summary>
    Public Property Rebuilt As Boolean

    ' ---------- files ----------

    ''' <summary>The opened files, to open them again after the window is rebuilt.</summary>
    Public Function OpenedPaths() As String()
        Return _files.Select(Function(f) f.FullPath).ToArray()
    End Function

    Private Sub OpenFiles()
        Using d As New OpenFileDialog With {.Filter = MediaFormat.DialogFilter(), .Multiselect = True, .InitialDirectory = _settings.LastFolder}
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
            _settings.LastFolder = Path.GetDirectoryName(d.FileName)
            AddPaths(d.FileNames)
        End Using
    End Sub

    Private Sub OpenFolder()
        Using d As New FolderBrowserDialog With {.InitialDirectory = _settings.LastFolder}
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
            _settings.LastFolder = d.SelectedPath
            AddPaths({d.SelectedPath})
        End Using
    End Sub

    Public Async Sub AddPaths(paths As String())
        Try
            Await AddPathsAsync(paths)
        Catch ex As Exception
            Fail(ex)
        End Try
    End Sub

    Private Sub Fail(ex As Exception)
        If IsDisposed Then Return
        Log.Write("Unexpected error", ex)
        SetBusy(False)
        _status.Say("")
        MsgDialog.Fail(Me, Lang.T("Κάτι πήγε στραβά", "Something went wrong"), ex.Message)
    End Sub

    ''' <summary>Opens files and folders (with everything inside). A GPX track opens its own window.</summary>
    Public Async Function AddPathsAsync(paths As String()) As Task(Of List(Of MediaFile))
        Dim none As New List(Of MediaFile)
        If paths Is Nothing OrElse paths.Length = 0 OrElse _busy Then Return none
        Dim gpx = paths.FirstOrDefault(Function(p) p.EndsWith(".gpx", StringComparison.OrdinalIgnoreCase))
        If gpx IsNot Nothing AndAlso paths.Length = 1 Then OpenGpx(gpx) : Return none
        SetBusy(True)
        _work = New CancellationTokenSource
        Dim ct = _work.Token
        Try
            _status.Say(Lang.T("Αναζήτηση αρχείων…", "Looking for files…"), -1, Lang.T("Διακοπή", "Stop"), Sub() _work?.Cancel(), "close")
            Dim known = _files.ToDictionary(Function(f) f.FullPath, StringComparer.OrdinalIgnoreCase)
            Dim all = Await Task.Run(Function() Expand(paths, ct))
            Dim fresh = all.Where(Function(p) Not known.ContainsKey(p)).Select(Function(p) New MediaFile(p, MediaFormat.ForFile(p))).ToList()
            _files.AddRange(fresh)
            _files.Sort(Function(a, b)
                            Dim d = StrCmpLogicalW(Path.GetDirectoryName(a.FullPath), Path.GetDirectoryName(b.FullPath))
                            Return If(d <> 0, d, StrCmpLogicalW(a.Name, b.Name))
                        End Function)
            FilesChanged()
            Dim done = 0
            For Each part In fresh.Chunk(40)
                If ct.IsCancellationRequested Then Exit For
                _status.Say(Lang.T($"Ανάγνωση… {done} από {fresh.Count}", $"Reading… {done} of {fresh.Count}"), done / fresh.Count, Lang.T("Διακοπή", "Stop"), Sub() _work?.Cancel(), "close")
                Await _reader.ReadAsync(part)
                If IsDisposed Then Return none
                done += part.Length
                FilesChanged()
            Next
            ' files that were not reached are not kept half open
            If _files.RemoveAll(Function(f) Not f.Loaded) > 0 Then FilesChanged()
            Dim placed = fresh.Where(Function(f) f.Point IsNot Nothing).ToList()
            If placed.Count > 0 Then _map.Fit(placed.Select(Function(f) f.Point))
            _status.Say(If(fresh.Count = 0, If(all.Count = 0, Lang.T("Δεν βρέθηκαν φωτογραφίες ή βίντεο", "No photos or videos found"), Lang.T("Είναι ήδη ανοιχτά", "Already open")),
                           Lang.Files(done) & ", " & Lang.T($"{placed.Count} με τοποθεσία", $"{placed.Count} with a location")))
            Return all.Select(Function(p) _files.FirstOrDefault(Function(f) f.FullPath.Equals(p, StringComparison.OrdinalIgnoreCase))).Where(Function(f) f IsNot Nothing).ToList()
        Finally
            _work = Nothing
            SetBusy(False)
        End Try
    End Function

    Private Shared Function Expand(paths As String(), ct As CancellationToken) As List(Of String)
        Dim list As New List(Of String)
        Dim o As New EnumerationOptions With {.RecurseSubdirectories = True, .IgnoreInaccessible = True}
        For Each p In paths
            Try
                If Directory.Exists(p) Then
                    For Each f In Directory.EnumerateFiles(p, "*", o)
                        If ct.IsCancellationRequested Then Return list
                        If MediaFormat.ForFile(f) IsNot Nothing Then list.Add(f)
                    Next
                ElseIf File.Exists(p) AndAlso MediaFormat.ForFile(p) IsNot Nothing Then
                    list.Add(Path.GetFullPath(p))
                End If
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                Log.Write("Could not open " & p, ex)
            End Try
        Next
        Return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
    End Function

    Private Sub FilesChanged()
        Dim show = _files.Where(Function(f) (_kind.Value = "all" OrElse f.IsVideo = (_kind.Value = "video")) AndAlso (_where.Value = "all" OrElse (f.Point IsNot Nothing) = (_where.Value = "with"))).ToList()
        _grid.EmptyText = If(_files.Count = 0, Lang.T("Σύρε εδώ φωτογραφίες, βίντεο ή φακέλους", "Drop photos, videos or folders here"), Lang.T("Κανένα αρχείο δεν ταιριάζει με τα φίλτρα", "No file matches the filters"))
        _grid.SetItems(show)
        _map.SetFiles(show)
        Text = If(_files.Count = 0, "MetaPin", "MetaPin · " & If(show.Count = _files.Count, Lang.Files(_files.Count), show.Count & " / " & Lang.Files(_files.Count)))
    End Sub

    Private Sub RemoveFromList()
        If _busy Then Return
        Dim gone = _grid.Selected().ToHashSet()
        _files.RemoveAll(Function(f) gone.Contains(f))
        FilesChanged()
    End Sub

    Private Sub SetBusy(on_ As Boolean)
        _busy = on_
        For Each b In {_open, _folder, _gpx, _hist, _gear} : b.Enabled = Not on_ : Next
        _map.CanPin = Not on_
        _details.SetEnabled(Not on_)
        ShowDraftState()
    End Sub

    ' ---------- the new location ----------

    Private Sub SelectionChanged()
        Dim sel = _grid.Selected()
        _map.SetSelected(sel)
        ' a pin that was put before anything was selected waits for the files
        Dim waiting = _draft IsNot Nothing AndAlso _moved AndAlso _details.Tag Is Nothing
        _details.Tag = If(sel.Count = 0, Nothing, "files")
        _details.SetFiles(sel)
        If Not (waiting AndAlso sel.Count > 0) Then LoadDraft(sel) Else ShowDraftState()
        If sel.Count > 0 AndAlso _draft IsNot Nothing AndAlso Not waiting Then _map.Reveal(_draft)
    End Sub

    ''' <summary>The common location of the files becomes the starting point.</summary>
    Private Sub LoadDraft(sel As List(Of MediaFile))
        _moved = False : _altTyped = False : _dirTyped = False : _altAuto = False
        Dim p = If(sel.Count > 0, sel(0).Point, Nothing)
        If sel.Any(Function(f) If(f.Point Is Nothing, p IsNot Nothing, Not f.Point.SamePlace(p))) Then p = Nothing
        _draft = p
        Dim num = Function(values As IEnumerable(Of Double?), digits As String) As String
                      Dim l = values.Distinct().ToList()
                      Return If(l.Count = 1 AndAlso l(0).HasValue, l(0).Value.ToString(digits, CultureInfo.InvariantCulture), "")
                  End Function
        _details.Altitude.Value = If(p Is Nothing, "", num(sel.Select(Function(f) f.Point.Alt), "0.#"))
        _details.Direction.Value = If(p Is Nothing, "", num(sel.Select(Function(f) f.Point.Direction), "0.#"))
        ShowDraft()
    End Sub

    Private Sub ShowDraft()
        _details.Place.Value = If(_draft Is Nothing, "", Coords.Format(_draft))
        _map.Pin = If(_moved, _draft, Nothing)      ' otherwise its own picture marks the spot
        ShowDraftState()
        FindAddress()
    End Sub

    Private Shared Function NumberOf(s As String, min As Double, max As Double, ByRef ok As Boolean) As Double?
        ok = True
        s = s.Trim().Replace(",", ".").Replace("−", "-")
        If s = "" Then Return Nothing
        Dim v As Double
        If Double.TryParse(s, NumberStyles.AllowLeadingSign Or NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, v) AndAlso v >= min AndAlso v <= max Then Return v
        ok = False
        Return Nothing
    End Function

    Private Sub ShowDraftState()
        Dim a, d As Boolean
        NumberOf(_details.Altitude.Value, -12000, 100000, a)
        NumberOf(_details.Direction.Value, 0, 360, d)
        _details.Altitude.Box.ForeColor = If(a, Theme.Ink, Theme.Danger)
        _details.Direction.Box.ForeColor = If(d, Theme.Ink, Theme.Danger)
        Dim typed = _details.Place.Value.Trim() <> If(_draft Is Nothing, "", Coords.Format(_draft)) AndAlso _details.Place.Value.Trim() <> ""
        _details.SetDraft(_draft IsNot Nothing, a AndAlso d AndAlso (typed OrElse (_draft IsNot Nothing AndAlso (_moved OrElse _altTyped OrElse _dirTyped OrElse _altAuto))))
    End Sub

    ''' <summary>A new place was chosen: on the map, by search, by paste or from another file.</summary>
    Private Sub PlacePin(p As GeoPoint, show As Boolean)
        _draft = New GeoPoint(p.Lat, p.Lon)
        _moved = True
        If p.Alt.HasValue Then
            _details.Altitude.Value = p.Alt.Value.ToString("0.#", CultureInfo.InvariantCulture)
            _altTyped = True
        ElseIf Not _altTyped OrElse _altAuto Then
            _details.Altitude.Value = ""        ' the height of the old place
        End If
        If p.Direction.HasValue Then _details.Direction.Value = p.Direction.Value.ToString("0.#", CultureInfo.InvariantCulture) : _dirTyped = True
        ShowDraft()
        If show Then _map.Reveal(_draft, 14)
        If _settings.AutoAltitude AndAlso Not p.Alt.HasValue AndAlso Not _altTyped Then FindAltitude(False)
    End Sub

    Private Async Sub FindAddress()
        _lookup.Cancel()
        _lookup = New CancellationTokenSource
        Dim ct = _lookup.Token, p = _draft
        _details.Address = ""
        If p Is Nothing Then Return
        Try
            Await Task.Delay(700, ct)
            Dim a = Await Geo.AddressAsync(p, ct)
            If Not ct.IsCancellationRequested AndAlso Not IsDisposed Then _details.Address = a
        Catch ex As OperationCanceledException
        End Try
    End Sub

    Private Async Sub FindAltitude(asked As Boolean)
        Dim p = _draft
        If p Is Nothing Then Return
        If Not asked Then Await Task.Delay(600)
        If IsDisposed OrElse Not ReferenceEquals(p, _draft) Then Return
        Dim h = Await Geo.AltitudeAsync(p, CancellationToken.None)
        If IsDisposed OrElse Not ReferenceEquals(p, _draft) OrElse (Not asked AndAlso _altTyped) Then Return
        If h.HasValue Then
            _details.Altitude.Value = h.Value.ToString("0.#", CultureInfo.InvariantCulture)
            _altAuto = True : _altTyped = False
            ShowDraftState()
        ElseIf asked Then
            _status.Say(Lang.T("Δεν βρέθηκε υψόμετρο (θέλει ίντερνετ)", "Couldn't get the altitude (internet needed)"))
        End If
    End Sub

    ''' <summary>The place in a text or link, or Nothing after telling the user why.</summary>
    Private Async Function Understand(text As String) As Task(Of GeoPoint)
        Dim link As String = Nothing
        Dim p = Coords.Parse(text, link)
        If p Is Nothing AndAlso link IsNot Nothing Then
            _status.Say(Lang.T("Άνοιγμα συνδέσμου…", "Opening the link…"))
            p = Await Geo.ResolveAsync(link, CancellationToken.None)
            If IsDisposed Then Return Nothing
            _status.Say(If(p Is Nothing, Lang.T("Δεν βρέθηκε μέρος σε αυτόν τον σύνδεσμο", "No place found in that link"), ""))
        ElseIf p Is Nothing Then
            _status.Say(Lang.T("Αυτό δεν είναι συντεταγμένες ή σύνδεσμος χάρτη", "That isn't coordinates or a map link"))
        End If
        Return p
    End Function

    Private Async Sub ReadPlace()
        Await ReadPlaceAsync()
    End Sub

    Private Async Function ReadPlaceAsync() As Task(Of Boolean)
        Dim t = _details.Place.Value.Trim()
        If _busy OrElse t = If(_draft Is Nothing, "", Coords.Format(_draft)) Then Return True
        If t = "" Then ShowDraft() : Return False
        Dim p = Await Understand(t)
        If p Is Nothing Then Return False
        PlacePin(p, True)
        Return True
    End Function

    Private Async Sub Search()
        Dim q = _search.Value.Trim()
        If q = "" Then Return
        Dim link As String = Nothing
        Dim p = Coords.Parse(q, link)
        If p IsNot Nothing OrElse link IsNot Nothing Then
            If p Is Nothing Then p = Await Understand(q)
            If p IsNot Nothing Then If _busy Then _map.Reveal(p, 14) Else PlacePin(p, True)
            Return
        End If
        _status.Say(Lang.T("Αναζήτηση…", "Searching…"))
        Try
            Dim found = Await Geo.SearchAsync(q, _map.Center, CancellationToken.None)
            If IsDisposed Then Return
            _status.Say(If(found.Count = 0, Lang.T("Δεν βρέθηκαν μέρη", "No places found"), ""))
            If found.Count > 0 Then ShowFound(found)
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is JsonException
            _status.Say(Lang.T("Η αναζήτηση θέλει σύνδεση στο ίντερνετ", "Search needs an internet connection"))
        End Try
    End Sub

    Private Sub ShowFound(found As List(Of FoundPlace))
        Dim m As New ContextMenuStrip With {.ShowImageMargin = False}
        For Each f In found
            Dim place = f
            Dim t = f.Name & If(f.Detail <> "", "  –  " & f.Detail, "")
            If t.Length > 90 Then t = t.Substring(0, 89) & "…"
            m.Items.Add(t.Replace("&", "&&"), Nothing, Sub()
                                                            ' only shows the place: a click then puts the pin exactly
                                                            If _busy Then _map.Go(place.Point, 15) Else PlacePin(place.Point, False) : _map.Go(place.Point, 15)
                                                        End Sub)
        Next
        Popup(m, _search, New Point(0, _search.Height + 2))
    End Sub

    Private Sub Popup(m As ContextMenuStrip, at As Control, where As Point)
        Theme.StyleMenu(m)
        AddHandler m.Closed, Sub() BeginInvoke(Sub() m.Dispose())
        m.Show(at, where)
    End Sub

    ' ---------- commands ----------

    Private Sub RunCommand(id As String)
        If _busy Then Return
        Select Case id
            Case "copy" : CopyPlace(CurrentPoint())
            Case "paste" : PastePlace()
            Case "from" : FromFile()
            Case "remove" : RemoveLocation()
            Case "altitude" : FindAltitude(True)
            Case "date"
                Using d As New DateDialog(_grid.Selected())
                    If d.ShowDialog(Me) = DialogResult.OK AndAlso d.Edit IsNot Nothing Then ApplyTo(_grid.Selected(), d.Edit)
                End Using
            Case "info"
                Using d As New InfoDialog(_grid.Selected())
                    If d.ShowDialog(Me) = DialogResult.OK Then ApplyTo(_grid.Selected(), d.Edit())
                End Using
            Case "tags" : ShowTags()
            Case "clean" : CleanCopies()
            Case "strip"
                Dim sel = _grid.Selected()
                If MsgDialog.Ask(Me, Lang.T("Αφαίρεση όλων των μεταδεδομένων;", "Remove all metadata?"),
                                 Lang.T($"{Lang.Files(sel.Count)}: σβήνονται τοποθεσία, ημερομηνίες, κάμερα και δημιουργός. Η εικόνα και η περιστροφή της μένουν ίδιες. Σε κινούμενες φωτογραφίες σβήνεται και το βιντεάκι, σε φωτογραφίες Ultra HDR το επίπεδο HDR. Τα βίντεο κρατούν την ώρα εγγραφής.",
                                        $"{Lang.Files(sel.Count)}: location, dates, camera and author are removed. The picture and its rotation stay the same. Motion photos also lose their short clip, Ultra HDR photos their HDR layer. Videos keep their recording time."),
                                 Lang.T("Αφαίρεση", "Remove"), True) Then ApplyTo(sel, New MetaEdit With {.StripAll = True})
        End Select
    End Sub

    Private Function CurrentPoint() As GeoPoint
        If _draft Is Nothing Then Return Nothing
        Dim a, d As Boolean
        Dim alt = NumberOf(_details.Altitude.Value, -12000, 100000, a), dir = NumberOf(_details.Direction.Value, 0, 360, d)
        Return _draft.WithExtra(If(a, alt, Nothing), If(d, dir, Nothing))
    End Function

    Private Sub CopyPlace(p As GeoPoint)
        If p Is Nothing Then Return
        _copied = p
        Try
            Clipboard.SetText(Coords.Format(p))
        Catch ex As ExternalException
            ' another program holds the clipboard; pasting inside MetaPin still works
        End Try
        _status.Say(Lang.T("Η τοποθεσία αντιγράφηκε: ", "Location copied: ") & Coords.Format(p))
    End Sub

    Private Async Sub PastePlace()
        Dim t = ""
        Try
            t = Clipboard.GetText().Trim()
        Catch ex As ExternalException
        End Try
        If _copied IsNot Nothing AndAlso (t = "" OrElse t = Coords.Format(_copied)) Then
            PlacePin(New GeoPoint(_copied.Lat, _copied.Lon, _copied.Alt), True)
        ElseIf t = "" Then
            _status.Say(Lang.T("Το πρόχειρο είναι άδειο: αντίγραψε πρώτα μια τοποθεσία", "The clipboard is empty: copy a location first"))
        Else
            Dim p = Await Understand(t)
            If p IsNot Nothing AndAlso Not _busy Then PlacePin(p, True)
        End If
    End Sub

    Private Async Sub FromFile()
        Using d As New OpenFileDialog With {.Filter = MediaFormat.DialogFilter(), .InitialDirectory = _settings.LastFolder, .Title = Lang.T("Αντιγραφή τοποθεσίας από…", "Copy the location of…")}
            If d.ShowDialog(Me) <> DialogResult.OK OrElse MediaFormat.ForFile(d.FileName) Is Nothing Then Return
            Dim f As New MediaFile(d.FileName, MediaFormat.ForFile(d.FileName))
            Try
                Await _reader.ReadAsync({f})
            Catch ex As Exception
                Fail(ex)
                Return
            End Try
            If IsDisposed Then Return
            If f.Point Is Nothing Then
                _status.Say(Lang.T("Αυτό το αρχείο δεν έχει τοποθεσία: ", "That file has no location: ") & f.Name)
            Else
                PlacePin(New GeoPoint(f.Point.Lat, f.Point.Lon, f.Point.Alt), True)
            End If
        End Using
    End Sub

    Private Async Sub SaveLocation()
        If _busy Then Return
        If Not Await ReadPlaceAsync() OrElse _draft Is Nothing OrElse Not _details.SaveButton.Enabled Then Return
        Dim sel = _grid.Selected()
        ApplyTo(sel, New MetaEdit With {.Gps = GpsAction.SetPoint, .Point = CurrentPoint(), .KeepAltitude = Not _moved AndAlso Not _altTyped, .KeepDirection = Not _dirTyped})
    End Sub

    Private Sub RemoveLocation()
        Dim sel = _grid.Selected().Where(Function(f) f.Point IsNot Nothing).ToList()
        If sel.Count = 0 Then Return
        If MsgDialog.Ask(Me, Lang.T("Αφαίρεση τοποθεσίας;", "Remove the location?"), Lang.T($"Σβήνεται από {Lang.Files(sel.Count)}, μαζί με τα ονόματα πόλης και χώρας.", $"It is removed from {Lang.Files(sel.Count)}, along with city and country names."), Lang.T("Αφαίρεση", "Remove"), True) Then ApplyTo(sel, MetaEdit.NoLocation())
    End Sub

    ''' <summary>Files dragged onto the map get that location at once.</summary>
    Private Async Sub DropOnMap(p As GeoPoint, paths As String())
        Try
            Await DropOnMapAsync(p, paths, True)
        Catch ex As Exception
            Fail(ex)
        End Try
    End Sub

    Public Async Function DropOnMapAsync(p As GeoPoint, paths As String(), ask As Boolean) As Task
        If _busy Then Return
        Dim files = Await AddPathsAsync(paths)          ' also finds those already open
        files = files.Where(Function(f) f.Format.Writable AndAlso f.ReadError = "").ToList()
        If files.Count = 0 OrElse IsDisposed Then Return
        If ask Then
            Dim had = files.Where(Function(f) f.Point IsNot Nothing).Count()
            If (had > 0 OrElse files.Count > 50) AndAlso Not MsgDialog.Ask(Me, Lang.T($"Νέα τοποθεσία σε {Lang.Files(files.Count)};", $"New location for {Lang.Files(files.Count)}?"),
                If(had > 0, Lang.T($"{had} έχουν ήδη τοποθεσία και θα αλλάξει.", $"{had} already have a location, which will change."), Coords.Format(p)), Lang.T("Αποθήκευση", "Save")) Then Return
        End If
        If _settings.AutoAltitude Then
            _status.Say(Lang.T("Υψόμετρο…", "Altitude…"))
            Using limit As New CancellationTokenSource(4000)
                p = p.WithExtra(Await Geo.AltitudeAsync(p, limit.Token), Nothing)
            End Using
            If IsDisposed Then Return
        End If
        Await ApplyAsync(files.Select(Function(f) (f, MetaEdit.Location(p))).ToList())
    End Function

    Private Sub ApplyTo(files As List(Of MediaFile), edit As MetaEdit)
        If edit.IsEmpty Then Return
        ApplyAll(files.Select(Function(f) (f, edit)).ToList())
    End Sub

    Private Async Sub ApplyAll(work As List(Of (File As MediaFile, Edit As MetaEdit)))
        Try
            Await ApplyAsync(work)
        Catch ex As Exception
            Fail(ex)
        End Try
    End Sub

    ''' <summary>Writes the changes one file after the other, then shows the result.</summary>
    Public Async Function ApplyAsync(work As List(Of (File As MediaFile, Edit As MetaEdit)), Optional quiet As Boolean = False) As Task(Of List(Of EditResult))
        Dim results As New List(Of EditResult)
        If _busy OrElse work.Count = 0 Then Return results
        SetBusy(True)
        _work = New CancellationTokenSource
        Dim ct = _work.Token, copy = _settings.SaveAsCopy
        Dim sel = _grid.Selected()
        Try
            For i = 0 To work.Count - 1
                If ct.IsCancellationRequested Then Exit For
                _status.Say(Lang.T($"Αποθήκευση… {i + 1} από {work.Count}", $"Saving… {i + 1} of {work.Count}"), i / work.Count, If(work.Count > 1, Lang.T("Διακοπή", "Stop"), ""), Sub() _work?.Cancel(), "close")
                Dim job = work(i)
                results.Add(Await Task.Run(Function() _editor.ApplyAsync(job.File.FullPath, job.Edit, copy, _settings)))
                If IsDisposed Then Return results
            Next
            ' read again what is really in the files now
            Dim changed = results.Where(Function(r) r.Ok).ToList()
            Dim again = changed.Where(Function(r) r.Status <> EditStatus.Copied).Select(Function(r) _files.FirstOrDefault(Function(f) f.FullPath = r.Source)).Where(Function(f) f IsNot Nothing).Distinct().ToList()
            Dim copies = changed.Where(Function(r) r.Status = EditStatus.Copied).Select(Function(r) New MediaFile(r.Output, MediaFormat.ForFile(r.Output))).ToList()
            For Each part In again.Concat(copies).Chunk(40)
                Await _reader.ReadAsync(part)
                If IsDisposed Then Return results
            Next
            For Each c In copies
                Dim c1 = c, at = _files.FindIndex(Function(f) f.FullPath = results.First(Function(r) r.Output = c1.FullPath).Source)
                _files.Insert(at + 1, c)
            Next
            _undo = results.Where(Function(r) r.CanUndo).Select(Function(r) r.HistoryId).ToList()
            _grid.SelectFiles(If(copies.Count > 0, copies, sel), copies.Count > 0)
            FilesChanged()
        Finally
            _work = Nothing
            SetBusy(False)
        End Try
        SelectionChanged()

        Dim ok = results.Where(Function(r) r.Ok).Count(), same = results.Where(Function(r) r.Status = EditStatus.Same).Count()
        Dim bad = results.Where(Function(r) Not r.Ok).ToList(), left = results.Where(Function(r) r.Leftover).ToList()
        Dim t = If(ok = same AndAlso ok > 0, Lang.T("Είχαν ήδη αυτές τις τιμές", "They already had these values"), Lang.T("Αποθηκεύτηκαν ", "Saved ") & Lang.Files(ok - same))
        If ok - same = 1 Then t = Lang.T("Αποθηκεύτηκε 1 αρχείο", "Saved 1 file")
        If ok = 0 Then t = Lang.T("Δεν αποθηκεύτηκε τίποτα", "Nothing was saved")
        If _undo.Count > 0 Then
            _status.Say(t, -1, Lang.T("Αναίρεση", "Undo"), Sub() UndoLast(), "undo")
        Else
            _status.Say(t)
        End If
        If quiet Then Return results
        If bad.Count > 0 Then
            MsgDialog.Fail(Me, Lang.T($"{Lang.Files(bad.Count)} δεν άλλαξαν", $"{Lang.Files(bad.Count)} not changed"),
                           String.Join(vbLf, bad.Take(8).Select(Function(r) Path.GetFileName(r.Source) & ": " & r.Detail)) & If(bad.Count > 8, vbLf & Lang.T($"και άλλα {bad.Count - 8}", $"and {bad.Count - 8} more"), ""))
        End If
        If left.Count > 0 Then TellLeftover(left)
        Return results
    End Function

    Private Sub TellLeftover(left As List(Of EditResult))
        MsgDialog.Fail(Me, Lang.T("Έμεινε κάποια τοποθεσία", "Some location is still there"),
                       Lang.T("Η κύρια τοποθεσία αφαιρέθηκε, αλλά αυτά τα αρχεία κρύβουν κι άλλη μέσα τους (π.χ. διαδρομή GPS μέσα στο βίντεο) που το MetaPin δεν μπορεί να σβήσει:", "The main location was removed, but these files hide more of it inside (e.g. a GPS track in the video) that MetaPin can't remove:") & vbLf & vbLf &
                       String.Join(vbLf, left.Take(8).Select(Function(r) Path.GetFileName(r.Source))))
    End Sub

    Public Async Sub UndoLast()
        If _busy OrElse _undo.Count = 0 Then Return
        Dim ids = _undo
        _undo = New List(Of Long)
        Await UndoAsync(ids)
    End Sub

    Private Async Function UndoAsync(ids As List(Of Long)) As Task
        SetBusy(True)
        Dim done = 0, problem = ""
        Try
            For Each id In ids
                Dim entry = _history.Find(id), one = id
                Try
                    _status.Say(Lang.T($"Αναίρεση… {done + 1} από {ids.Count}", $"Undoing… {done + 1} of {ids.Count}"), done / ids.Count)
                    Await Task.Run(Sub() _history.Undo(one))
                    done += 1
                    Dim f = _files.FirstOrDefault(Function(x) x.FullPath.Equals(entry.File, StringComparison.OrdinalIgnoreCase))
                    If f IsNot Nothing Then Await _reader.ReadAsync({f})
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                    problem = If(entry Is Nothing, "", Path.GetFileName(entry.File) & ": ") & ex.Message
                End Try
                If IsDisposed Then Return
            Next
        Finally
            SetBusy(False)
        End Try
        FilesChanged()
        SelectionChanged()
        _status.Say(Lang.T("Αναιρέθηκε σε ", "Undone in ") & Lang.Files(done))
        If problem <> "" Then MsgDialog.Fail(Me, Lang.T("Δεν αναιρέθηκαν όλα", "Not everything was undone"), problem)
    End Function

    Private Async Sub CleanCopies()
        Dim sel = _grid.Selected().Where(Function(f) f.Format.Writable AndAlso f.ReadError = "").ToList()
        If sel.Count = 0 Then Return
        Dim folder = "", everything = False
        Using d As New CleanDialog(sel.Count, Path.Combine(Path.GetDirectoryName(sel(0).FullPath), Lang.T("Καθαρά", "Clean")))
            If d.ShowDialog(Me) <> DialogResult.OK OrElse d.Folder = "" Then Return
            folder = d.Folder : everything = d.Everything
        End Using
        Try
            Directory.CreateDirectory(folder)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
            MsgDialog.Fail(Me, Lang.T("Δεν ανοίγει αυτός ο φάκελος", "That folder can't be used"), ex.Message)
            Return
        End Try
        Dim results As New List(Of EditResult)
        SetBusy(True)
        _work = New CancellationTokenSource
        Dim ct = _work.Token
        Try
            For i = 0 To sel.Count - 1
                If ct.IsCancellationRequested Then Exit For
                Dim f = sel(i)
                _status.Say(Lang.T($"Αντίγραφα… {i + 1} από {sel.Count}", $"Copies… {i + 1} of {sel.Count}"), i / sel.Count, Lang.T("Διακοπή", "Stop"), Sub() _work?.Cancel(), "close")
                results.Add(Await Task.Run(Function() _editor.CleanCopyAsync(f.FullPath, folder, everything)))
                If IsDisposed Then Return
            Next
        Catch ex As Exception
            Fail(ex)
            Return
        Finally
            _work = Nothing
            SetBusy(False)
        End Try
        Dim ok = results.Where(Function(r) r.Ok).ToList(), bad = results.Where(Function(r) Not r.Ok).ToList()
        If ok.Count > 0 Then
            _status.Say(Lang.T("Έτοιμα: ", "Ready: ") & Lang.Files(ok.Count), -1, Lang.T("Άνοιγμα φακέλου", "Open folder"), Sub() Explorer.Reveal(ok(0).Output), "folder")
        Else
            _status.Say("")
        End If
        If bad.Count > 0 Then MsgDialog.Fail(Me, Lang.T("Κάποια αντίγραφα δεν έγιναν", "Some copies were not made"), String.Join(vbLf, bad.Take(8).Select(Function(r) Path.GetFileName(r.Source) & ": " & r.Detail)))
        Dim left = ok.Where(Function(r) r.Leftover).ToList()
        If left.Count > 0 Then TellLeftover(left)
    End Sub

    Private Sub ShowTags()
        Dim f = _grid.Selected().FirstOrDefault()
        If f Is Nothing OrElse _busy OrElse f.ReadError <> "" Then Return
        Using d As New TagsDialog(f, _reader, Async Function(edit)
                                                  Dim r = Await ApplyAsync(New List(Of (MediaFile, MetaEdit)) From {(f, edit)})
                                                  Return If(r.Count = 1 AndAlso r(0).Ok, r(0).Output, Nothing)
                                              End Function)
            d.ShowDialog(Me)
        End Using
    End Sub

    Private Sub OpenGpx(track As String)
        If _busy Then Return
        Dim sel = _grid.Selected()
        If sel.Count < 2 Then sel = _grid.Items.ToList()
        If sel.Count = 0 Then
            _status.Say(Lang.T("Άνοιξε πρώτα τις φωτογραφίες που θέλεις", "Open the photos first"))
            Return
        End If
        Using d As New GpxDialog(sel, _settings, _thumbs)
            If track IsNot Nothing Then d.LoadTrack(track)
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
            ApplyAll(d.Matches.Select(Function(m) (m.File, New MetaEdit With {.Gps = GpsAction.SetPoint, .Point = m.Point, .KeepDirection = True})).ToList())
        End Using
    End Sub

    Private Sub OpenHistory()
        Using d As New HistoryDialog(_history, Function(e) UndoAsync(New List(Of Long) From {e.Id}))
            d.ShowDialog(Me)
        End Using
    End Sub

    Private Sub OpenSettings()
        Using d As New SettingsDialog(_settings, _history)
            Dim answer = d.ShowDialog(Me)
            If answer <> DialogResult.OK AndAlso answer <> DialogResult.Retry Then Return
            If d.Store() Then
                Rebuild = True
                Close()
            ElseIf answer = DialogResult.Retry Then
                CheckForUpdate(True)
            End If
        End Using
    End Sub

    ' ---------- menus and keys ----------

    Private Sub GridMenu()
        Dim sel = _grid.Selected()
        If sel.Count = 0 OrElse _busy Then Return
        Dim m As New ContextMenuStrip With {.ShowImageMargin = False}
        If sel.Count = 1 Then
            m.Items.Add(Lang.T("Άνοιγμα αρχείου", "Open the file"), Nothing, Sub() Explorer.Open(sel(0).FullPath))
            m.Items.Add(Lang.T("Εμφάνιση στον φάκελο", "Show in its folder"), Nothing, Sub() Explorer.Reveal(sel(0).FullPath))
            m.Items.Add(Lang.T("Όλα τα πεδία…", "All tags…"), Nothing, Sub() ShowTags())
            m.Items.Add(New ToolStripSeparator)
            If sel(0).Point IsNot Nothing Then m.Items.Add(Lang.T("Αντιγραφή τοποθεσίας", "Copy location"), Nothing, Sub() CopyPlace(sel(0).Point))
        End If
        If sel.Any(Function(f) f.Format.Writable) Then m.Items.Add(Lang.T("Επικόλληση τοποθεσίας", "Paste location"), Nothing, Sub() PastePlace())
        If sel.Any(Function(f) f.Point IsNot Nothing AndAlso f.Format.Writable) Then m.Items.Add(Lang.T("Αφαίρεση τοποθεσίας…", "Remove location…"), Nothing, Sub() RemoveLocation())
        m.Items.Add(New ToolStripSeparator)
        m.Items.Add(Lang.T("Κλείσιμο (μένουν στον δίσκο)", "Close (they stay on the disk)"), Nothing, Sub() RemoveFromList())
        Popup(m, _grid, _grid.PointToClient(Cursor.Position))
    End Sub

    Private Sub MapMenu(p As GeoPoint)
        Dim m As New ContextMenuStrip With {.ShowImageMargin = False}
        If Not _busy Then m.Items.Add(Lang.T("Καρφίτσα εδώ", "Put the pin here"), Nothing, Sub() PlacePin(p, False))
        m.Items.Add(Lang.T("Αντιγραφή συντεταγμένων", "Copy coordinates"), Nothing, Sub() CopyPlace(p))
        m.Items.Add(Lang.T("Άνοιγμα στο Google Maps", "Open in Google Maps"), Nothing, Sub() Explorer.Open("https://www.google.com/maps/search/?api=1&query=" & Coords.Format(p).Replace(" ", "")))
        Popup(m, _map, _map.PointToClient(Cursor.Position))
    End Sub

    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, k As Keys) As Boolean
        Dim typing = False, c As Control = ActiveControl
        Do While c IsNot Nothing
            If TypeOf c Is TextBox Then typing = True
            Dim inner = TryCast(c, ContainerControl)
            c = If(inner Is Nothing, Nothing, inner.ActiveControl)
        Loop
        Select Case k
            Case Keys.Control Or Keys.O : If Not _busy Then OpenFiles()
                Return True
            Case Keys.Control Or Keys.Shift Or Keys.O : If Not _busy Then OpenFolder()
                Return True
            Case Keys.Control Or Keys.S : SaveLocation() : Return True
            Case Keys.Control Or Keys.F : _search.Box.Focus() : _search.Box.SelectAll() : Return True
        End Select
        If Not typing Then
            Select Case k
                Case Keys.Control Or Keys.A : _grid.SelectAll() : Return True
                Case Keys.Control Or Keys.C : RunCommand("copy") : Return True
                Case Keys.Control Or Keys.V : If _grid.Selected().Count > 0 Then RunCommand("paste")
                    Return True
                Case Keys.Control Or Keys.Z : UndoLast() : Return True
            End Select
        End If
        Return MyBase.ProcessCmdKey(msg, k)
    End Function

    ' ---------- for the self test ----------

    Friend ReadOnly Property TestFiles As List(Of MediaFile)
        Get
            Return _files
        End Get
    End Property
    Friend ReadOnly Property TestMap As MapView
        Get
            Return _map
        End Get
    End Property
    Friend ReadOnly Property TestGrid As FileGrid
        Get
            Return _grid
        End Get
    End Property
    Friend ReadOnly Property TestDetails As DetailsView
        Get
            Return _details
        End Get
    End Property
    Friend ReadOnly Property TestStatus As StatusLine
        Get
            Return _status
        End Get
    End Property
    Friend ReadOnly Property TestBusy As Boolean
        Get
            Return _busy
        End Get
    End Property
    Friend ReadOnly Property TestReader As MetaReader
        Get
            Return _reader
        End Get
    End Property
    Friend ReadOnly Property TestThumbs As ThumbStore
        Get
            Return _thumbs
        End Get
    End Property
    Friend ReadOnly Property TestHistory As History
        Get
            Return _history
        End Get
    End Property
    Friend Sub TestFound(places As List(Of FoundPlace))
        ShowFound(places)
    End Sub
    Friend Sub TestPin(p As GeoPoint)
        PlacePin(p, False)
    End Sub
End Class
