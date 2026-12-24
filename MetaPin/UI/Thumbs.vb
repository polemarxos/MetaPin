Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Threading
Imports System.Windows.Forms

''' <summary>
''' Small pictures of the files, made in the background. First from Windows (it knows HEIC, RAW and video when their
''' support is installed), then from the file itself, then from the preview stored inside it.
''' </summary>
Public Class ThumbStore
    Implements IDisposable

    Private Const Side As Integer = 256
    Private Const Keep As Integer = 700
    Private ReadOnly _done As New Dictionary(Of String, Bitmap)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly _order As New LinkedList(Of String)
    Private ReadOnly _queue As New List(Of MediaFile)
    Private ReadOnly _busy As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly _gate As New Object
    Private ReadOnly _signal As New SemaphoreSlim(0)
    Private ReadOnly _ui As Control
    Private ReadOnly _reader As MetaReader
    Private _closed As Boolean
    Public Event Ready As EventHandler

    Public Sub New(ui As Control, reader As MetaReader)
        _ui = ui
        _reader = reader
        For i = 1 To 2
            Dim t As New Thread(AddressOf Work) With {.IsBackground = True, .Name = "Thumbnails " & i}
            t.SetApartmentState(ApartmentState.STA)
            t.Start()
        Next
    End Sub

    ''' <summary>The picture, or Nothing while it is being made (Ready is raised later). Only for the window's thread.</summary>
    Public Function [Get](f As MediaFile) As Bitmap
        Dim b As Bitmap = Nothing
        SyncLock _gate
            If _done.TryGetValue(f.FullPath, b) Then Return b
            If Not _busy.Contains(f.FullPath) Then
                ' the one asked last is made first: it is what the user looks at now
                _queue.Remove(f)
                _queue.Add(f)
                If _queue.Count > 300 Then _queue.RemoveAt(0)
                _signal.Release()
            End If
        End SyncLock
        Return Nothing
    End Function

    Public Sub Forget(path As String)
        SyncLock _gate
            If _done.Remove(path) Then _order.Remove(path)
        End SyncLock
    End Sub

    Private Sub Work()
        Do
            _signal.Wait()
            If _closed Then Return
            Dim f As MediaFile = Nothing
            SyncLock _gate
                If _queue.Count = 0 Then Continue Do
                f = _queue(_queue.Count - 1)
                _queue.RemoveAt(_queue.Count - 1)
                If _done.ContainsKey(f.FullPath) OrElse Not _busy.Add(f.FullPath) Then Continue Do
            End SyncLock
            Dim b As Bitmap = Nothing
            Try
                b = Make(f)
            Catch ex As Exception
                Log.Write("Thumbnail: " & f.Name, ex)
            End Try
            If _closed Then Return
            Try
                _ui.BeginInvoke(Sub() Store(f.FullPath, b))
            Catch ex As InvalidOperationException
                Return      ' the window is closed
            End Try
        Loop
    End Sub

    Private Sub Store(path As String, b As Bitmap)
        SyncLock _gate
            _busy.Remove(path)
            _done(path) = b          ' Nothing = no picture, don't try again
            _order.AddLast(path)
            Do While _order.Count > Keep
                Dim old = _order.First.Value
                _order.RemoveFirst()
                Dim o As Bitmap = Nothing
                If _done.Remove(old, o) Then o?.Dispose()
            Loop
        End SyncLock
        RaiseEvent Ready(Me, EventArgs.Empty)
    End Sub

    Private Function Make(f As MediaFile) As Bitmap
        Dim ext = Path.GetExtension(f.FullPath).ToLowerInvariant()
        Dim gdi = {".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".gif", ".bmp", ".tif", ".tiff", ".ico"}.Contains(ext)
        Dim b As Bitmap = Nothing
        ' Windows shows see-through pictures on black, so those are drawn here
        If ext <> ".png" AndAlso ext <> ".gif" AndAlso ext <> ".ico" Then b = ShellThumb.Load(f.FullPath, Side)
        If b Is Nothing AndAlso gdi Then
            Try
                Using s As New FileStream(f.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
                    b = Shrink(s, 0)
                End Using
            Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is ExternalException OrElse TypeOf ex Is OutOfMemoryException
            End Try
        End If
        If b Is Nothing Then
            Dim data = _reader.PreviewAsync(f.FullPath).GetAwaiter().GetResult()
            If data IsNot Nothing Then
                Try
                    Using s As New MemoryStream(data)
                        b = Shrink(s, If(f.IsVideo, 0, f.Rotation))
                    End Using
                Catch ex As ArgumentException
                End Try
            End If
        End If
        Return b
    End Function

    ''' <summary>A smaller copy, turned the way the picture says (or by fallback degrees when it doesn't say).</summary>
    Private Shared Function Shrink(s As Stream, fallback As Integer) As Bitmap
        Using src = Image.FromStream(s, False, False)
            Dim turn = 1
            If src.PropertyIdList.Contains(&H112) Then turn = src.GetPropertyItem(&H112).Value(0) Else turn = If(fallback = 90, 6, If(fallback = 180, 3, If(fallback = 270, 8, 1)))
            Dim k = Math.Min(1.0, Side / Math.Max(src.Width, src.Height))
            Dim b As New Bitmap(Math.Max(1, CInt(src.Width * k)), Math.Max(1, CInt(src.Height * k)), Imaging.PixelFormat.Format32bppPArgb)
            Using g = Graphics.FromImage(b), a As New Imaging.ImageAttributes
                g.InterpolationMode = InterpolationMode.HighQualityBicubic
                g.PixelOffsetMode = PixelOffsetMode.HighQuality
                a.SetWrapMode(WrapMode.TileFlipXY)
                g.DrawImage(src, New Rectangle(0, 0, b.Width, b.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, a)
            End Using
            Dim flips = {RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipNone, RotateFlipType.RotateNoneFlipY, RotateFlipType.Rotate90FlipX, RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate270FlipNone}
            If turn >= 2 AndAlso turn <= 8 Then b.RotateFlip(flips(turn - 1))
            Return b
        End Using
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        _closed = True
        _signal.Release(2)
    End Sub
End Class

''' <summary>The thumbnail Explorer would show.</summary>
Public Module ShellThumb
    <ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)>
    Private Interface IShellItemImageFactory
        <PreserveSig> Function GetImage(size As NativeSize, flags As Integer, ByRef bitmap As IntPtr) As Integer
    End Interface

    <StructLayout(LayoutKind.Sequential)>
    Private Structure NativeSize
        Public Cx As Integer
        Public Cy As Integer
    End Structure

    <DllImport("shell32.dll", CharSet:=CharSet.Unicode, PreserveSig:=True)>
    Private Function SHCreateItemFromParsingName(path As String, bc As IntPtr, ByRef iid As Guid, <MarshalAs(UnmanagedType.Interface)> ByRef item As IShellItemImageFactory) As Integer
    End Function

    <DllImport("gdi32.dll")>
    Private Function DeleteObject(h As IntPtr) As Boolean
    End Function

    ''' <summary>Off in tests on systems without real thumbnails.</summary>
    Public Property Enabled As Boolean = True

    Public Function Load(file As String, side As Integer) As Bitmap
        If Not Enabled Then Return Nothing
        Dim item As IShellItemImageFactory = Nothing, h As IntPtr = IntPtr.Zero
        Try
            Dim iid = GetType(IShellItemImageFactory).GUID
            If SHCreateItemFromParsingName(file, IntPtr.Zero, iid, item) <> 0 OrElse item Is Nothing Then Return Nothing
            ' 8 = only a real thumbnail, not the icon of the program
            If item.GetImage(New NativeSize With {.Cx = side, .Cy = side}, 8, h) <> 0 OrElse h = IntPtr.Zero Then Return Nothing
            Using t = Image.FromHbitmap(h)
                Return New Bitmap(t)
            End Using
        Catch ex As Exception When TypeOf ex Is COMException OrElse TypeOf ex Is InvalidCastException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is ExternalException OrElse TypeOf ex Is NotImplementedException
            Return Nothing
        Finally
            If h <> IntPtr.Zero Then DeleteObject(h)
            If item IsNot Nothing Then Marshal.ReleaseComObject(item)
        End Try
    End Function
End Module
