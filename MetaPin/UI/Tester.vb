Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>
''' MetaPin.exe --selftest [folder for results] [folder with photos]: opens the photos, changes them like a user would
''' and takes pictures of every window. Works on copies. Used by the automatic build.
''' </summary>
Public Module Tester
    Private _out As String
    Private _failed As Integer

    Private Sub Say(ok As Boolean, text As String)
        If Not ok Then _failed += 1
        File.AppendAllText(Path.Combine(_out, "selftest.txt"), If(ok, "ok    ", "FAIL  ") & text & Environment.NewLine)
    End Sub

    Public Function Run(outDir As String, photos As String) As Integer
        _out = Path.GetFullPath(outDir)
        Directory.CreateDirectory(_out)
        ' there is no Application.Run here, so the window's thread is set up by hand
        WindowsFormsSynchronizationContext.AutoInstall = False
        SynchronizationContext.SetSynchronizationContext(New WindowsFormsSynchronizationContext)
        ShellThumb.Enabled = Environment.GetEnvironmentVariable("METAPIN_SCREEN") <> "1"
        For Each look In {(True, True), (False, False)}
            Theme.Dark = look.Item1
            Lang.Greek = look.Item2
            Dim tag = If(look.Item1, "dark-el", "light-en")
            Dim work = Path.Combine(_out, "files-" & tag, "Διακοπές 100%d")
            Paths.BaseDir = Path.Combine(_out, "app-" & tag)
            Directory.CreateDirectory(work)
            Directory.CreateDirectory(Paths.BaseDir)
            If Directory.Exists(Path.Combine(photos, "map-cache")) Then CopyAll(Path.Combine(photos, "map-cache"), Paths.TileCache)
            For Each f In Directory.GetFiles(photos) : File.Copy(f, Path.Combine(work, Path.GetFileName(f)), True) : Next
            Try
                Windows(tag, work)
            Catch ex As Exception
                Say(False, "windows " & tag & ": " & ex.ToString())
            End Try
        Next
        If File.Exists(Log.FilePath) Then Say(True, "log: " & File.ReadAllText(Log.FilePath))
        Say(_failed = 0, "finished")
        Return If(_failed = 0, 0, 2)
    End Function

    Private Sub CopyAll(from As String, target As String)
        For Each f In Directory.GetFiles(from, "*", SearchOption.AllDirectories)
            Dim t = Path.Combine(target, Path.GetRelativePath(from, f))
            Directory.CreateDirectory(Path.GetDirectoryName(t))
            File.Copy(f, t, True)
        Next
    End Sub

    Private Sub Wait(ms As Integer)
        Dim t = Stopwatch.StartNew()
        While t.ElapsedMilliseconds < ms
            Application.DoEvents()
            Thread.Sleep(10)
        End While
    End Sub

    Private Sub WaitFor(t As Task, what As String)
        Dim c = Stopwatch.StartNew()
        While Not t.IsCompleted AndAlso c.Elapsed.TotalSeconds < 90
            Application.DoEvents()
            Thread.Sleep(10)
        End While
        Say(t.IsCompletedSuccessfully, what & If(t.IsFaulted, ": " & t.Exception.ToString(), "") & $" ({c.Elapsed.TotalSeconds:0.0} s)")
    End Sub

    Private Sub Shot(f As Form, name As String, Optional settle As Integer = 900)
        f.Location = Point.Empty
        f.Activate()
        Wait(settle)
        Using b As New Bitmap(f.Width, f.Height)
            If Environment.GetEnvironmentVariable("METAPIN_SCREEN") = "1" Then
                Using g = Graphics.FromImage(b)
                    g.CopyFromScreen(f.Location, Point.Empty, b.Size)
                End Using
            Else
                f.DrawToBitmap(b, New Rectangle(Point.Empty, b.Size))
            End If
            b.Save(Path.Combine(_out, name & ".png"))
            CheckRows(f, b, name)
        End Using
        CheckLayout(f, name)
    End Sub

    ''' <summary>Every visible row of a list must have something written in it.</summary>
    Private Sub CheckRows(f As Form, b As Bitmap, name As String)
        For Each l In f.Controls.Cast(Of Control).SelectMany(Function(c) c.Controls.OfType(Of RowList)())
            For i = l.TopIndex To l.Items.Count - 1
                Dim r = l.GetItemRectangle(i)
                If r.Bottom > l.ClientSize.Height Then Exit For
                Dim o = f.PointToClient(l.PointToScreen(r.Location)) + New Size(f.PointToScreen(Point.Empty) - New Size(f.Location))
                Dim colours = New HashSet(Of Integer)
                For x = o.X + Dip(4) To o.X + Dip(300)
                    For y = o.Y + 2 To o.Y + r.Height - 3
                        If x < b.Width AndAlso y < b.Height Then colours.Add(b.GetPixel(x, y).ToArgb())
                    Next
                Next
                If colours.Count < 3 Then Say(False, $"{name}: row {i} of the list is empty")
            Next
        Next
    End Sub

    ''' <summary>Finds controls that stick out of their parent, overlap, or have text that does not fit.</summary>
    Private Sub CheckLayout(c As Control, name As String)
        Dim shown = c.Controls.Cast(Of Control).Where(Function(k) k.Visible AndAlso k.Width > 0).ToList()
        Dim scrolls = TypeOf c Is ScrollableControl AndAlso DirectCast(c, ScrollableControl).AutoScroll
        For Each k In shown
            Dim id = $"{name}: {k.GetType().Name} '{k.Text}'"
            If TypeOf k Is VScrollBar Then Continue For
            If k.Left < -1 OrElse k.Right > c.ClientSize.Width + 1 OrElse (Not scrolls AndAlso (k.Top < -1 OrElse k.Bottom > c.ClientSize.Height + 1)) Then Say(False, id & $" sticks out {k.Bounds} of {c.ClientSize}")
            If TypeOf k Is Btn AndAlso k.Text <> "" Then
                Dim b = DirectCast(k, Btn)
                If TextWidth(b.Text, b.Font) + If(b.IconName Is Nothing, 0, Dip(b.IconSize + 8)) + If(b.ShowArrow, Dip(38), Dip(8)) > b.Width Then Say(False, id & " text is cut")
            End If
            If TypeOf k Is Field Then
                Dim t = DirectCast(k, Field).Box
                If t.PlaceholderText <> "" AndAlso TextWidth(t.PlaceholderText, t.Font) > t.Width Then Say(False, id & $" placeholder is cut: {t.PlaceholderText}")
                If t.Text <> "" AndAlso Not t.Multiline AndAlso Not t.Text.Contains("\"c) AndAlso TextWidth(t.Text, t.Font) > t.Width Then Say(False, id & $" text is cut: {t.Text}")
            End If
            If TypeOf k Is Label AndAlso k.Text <> "" Then
                Dim need = TextRenderer.MeasureText(k.Text, k.Font, New Size(k.Width, 9999), TextFormatFlags.WordBreak)
                If need.Height > k.Height + Dip(3) Then Say(False, id & $" needs {need.Height} px, has {k.Height}")
            End If
            If Not TypeOf k Is Field Then CheckLayout(k, name)
        Next
        For i = 0 To shown.Count - 1
            For j = i + 1 To shown.Count - 1
                If shown(i).Bounds.IntersectsWith(shown(j).Bounds) Then Say(False, $"{name}: {shown(i).GetType().Name} '{shown(i).Text}' overlaps {shown(j).GetType().Name} '{shown(j).Text}'")
            Next
        Next
    End Sub

    Private Sub Windows(tag As String, work As String)
        Dim settings As New AppSettings With {.WindowW = Dip(1360), .WindowH = Dip(840), .AutoAltitude = False, .CameraOffsetMinutes = 180}
        Using f As New MainForm(settings)
            f.Show()
            Shot(f, tag & "-0-empty", 2500)
            WaitFor(f.AddPathsAsync({work}), "open the folder")
            Say(f.TestFiles.Count = Directory.GetFiles(work).Where(Function(x) MediaFormat.ForFile(x) IsNot Nothing).Count(), $"{f.TestFiles.Count} files, {f.TestFiles.Where(Function(x) x.Point IsNot Nothing).Count()} with a location")
            Say(f.TestFiles.All(Function(x) x.ReadError = ""), "all readable " & String.Join("; ", f.TestFiles.Where(Function(x) x.ReadError <> "").Select(Function(x) x.Name & " " & x.ReadError)))
            Shot(f, tag & "-1-open", 6000)
            Dim photo = f.TestFiles.First(Function(x) x.Format.Name = "JPEG" AndAlso x.Point IsNot Nothing)
            f.TestGrid.SelectFiles({photo})
            Shot(f, tag & "-2-one", 1500)

            ' pin, save, undo
            Dim spot = New GeoPoint(37.971532, 23.725749), before = photo.Point
            f.TestPin(spot)
            f.TestMap.Go(spot, 15)
            Shot(f, tag & "-3-pin", 2500)
            f.TestDetails.SaveButton.PerformClick()
            WaitIdle(f)
            Say(photo.Point IsNot Nothing AndAlso photo.Point.SamePlace(spot), "save the pin: " & f.TestStatus.Message)
            f.UndoLast()
            WaitIdle(f)
            Say(photo.Point IsNot Nothing AndAlso photo.Point.SamePlace(before), "undo: " & f.TestStatus.Message)

            ' files dropped on the map
            Dim three = f.TestFiles.Where(Function(x) x.Format.Writable).Take(3).ToList()
            Dim places = three.Select(Function(x) x.Point).ToList()
            Dim drop = New GeoPoint(36.4618, 25.3753)
            WaitFor(f.DropOnMapAsync(drop, three.Select(Function(x) x.FullPath).ToArray(), False), "drop on the map")
            Say(three.All(Function(x) x.Point IsNot Nothing AndAlso x.Point.SamePlace(drop)), "dropped files have the location")
            f.TestGrid.SelectFiles(three)
            Shot(f, tag & "-4-three", 2500)
            f.UndoLast()
            WaitIdle(f)
            Say(three.Zip(places).All(Function(z) If(z.Item2 Is Nothing, z.Item1.Point Is Nothing, z.Item1.Point IsNot Nothing AndAlso z.Item1.Point.SamePlace(z.Item2))), "undo of three")

            ' a menu, used with the keyboard (not on Wine: its menus stop the program)
            If Environment.GetEnvironmentVariable("METAPIN_SCREEN") <> "1" Then
                f.Activate()
                f.TestFound(New List(Of FoundPlace) From {New FoundPlace With {.Name = "Α", .Detail = "1", .Point = New GeoPoint(38, 22)}, New FoundPlace With {.Name = "Β", .Detail = "2", .Point = New GeoPoint(39.5, 21.5)}})
                Wait(500)
                SendKeys.SendWait("{DOWN}{DOWN}{ENTER}")
                Wait(800)
                Say(f.TestDetails.Place.Value = "39.500000, 21.500000", "chose from a menu: " & f.TestDetails.Place.Value)
            End If

            f.Size = f.MinimumSize
            Shot(f, tag & "-5-small")
            f.TestGrid.SelectAll()
            Shot(f, tag & "-6-all")

            Dim some = f.TestFiles.Take(4).ToList()
            Dim gpx = New GpxDialog(f.TestFiles, settings, f.TestThumbs)
            Dim track = Directory.GetFiles(work, "*.gpx").FirstOrDefault()
            If track IsNot Nothing Then gpx.LoadTrack(track)
            Dim shift = New DateDialog(some)
            shift.Turn(True)
            Dim one = New DateDialog(New List(Of MediaFile) From {photo})
            one.Turn(False)
            For Each d In {(DirectCast(New SettingsDialog(settings, f.TestHistory), Form), "7-settings"), (one, "8-date"), (shift, "9-shift"), (New InfoDialog(some), "10-info"),
                           (New TagsDialog(photo, f.TestReader, Nothing), "11-tags"), (New TagDialog(Nothing), "12-tag"), (gpx, "13-gpx"), (New HistoryDialog(f.TestHistory, Nothing), "14-history"), (New CleanDialog(3, work), "15-clean")}
                Using d.Item1
                    d.Item1.Show(f)
                    Shot(d.Item1, tag & "-" & d.Item2, 2000)
                End Using
            Next
            Say(gpx.Matches.Count > 0 OrElse track Is Nothing, $"{gpx.Matches.Count} photos found on the track")
        End Using
        Say(Directory.GetFiles(work, "~metapin*").Length = 0, "no leftover files")
    End Sub

    Private Sub WaitIdle(f As MainForm)
        Wait(300)
        Dim c = Stopwatch.StartNew()
        While f.TestBusy AndAlso c.Elapsed.TotalSeconds < 60
            Application.DoEvents()
            Thread.Sleep(10)
        End While
        Wait(100)
    End Sub
End Module
