Imports System.Globalization
Imports System.Text.RegularExpressions

''' <summary>Turns whatever the user pastes (numbers, degrees, map links) into a place.</summary>
Public Module Coords
    Private Const NUM As String = "-?\d{1,3}(?:\.\d+)?"
    Private ReadOnly Inv As CultureInfo = CultureInfo.InvariantCulture

    Private ReadOnly UrlPatterns As String() = {
        $"!3d({NUM})!4d({NUM})",
        $"[?&#](?:q|query|ll|sll|center|destination|daddr|coordinate|coordinates|loc|point)=(?:loc:)?\s*({NUM})\s*[, ~]\s*({NUM})",
        $"[?&]cp=({NUM})~({NUM})",
        $"mlat=({NUM})&mlon=({NUM})",
        $"@({NUM}),({NUM})",
        $"#map=\d+(?:\.\d+)?/({NUM})/({NUM})",
        $"geo:({NUM}),({NUM})",
        $"/maps/(?:search|dir|place)/\+?({NUM}),\+?({NUM})"}

    ''' <summary>The place in a text, or Nothing. When the text is a short map link that has to be opened first, link is set.</summary>
    Public Function Parse(input As String, ByRef link As String) As GeoPoint
        link = Nothing
        Dim raw = If(input, "").Trim()
        If raw = "" Then Return Nothing
        Dim m = Regex.Match(raw, "(https?://\S+|geo:\S+)", RegexOptions.IgnoreCase)
        If m.Success Then
            Dim p = FromUrl(m.Value)
            If p IsNot Nothing Then Return p
            If m.Value.StartsWith("http", StringComparison.OrdinalIgnoreCase) Then link = m.Value
            Return Nothing
        End If
        Return FromText(raw)
    End Function

    Public Function FromUrl(url As String) As GeoPoint
        Dim s = url
        Try
            s = Uri.UnescapeDataString(url)
        Catch
        End Try
        For Each pat In UrlPatterns
            Dim m = Regex.Match(s, pat, RegexOptions.IgnoreCase)
            If Not m.Success Then Continue For
            Dim lat = Double.Parse(m.Groups(1).Value, Inv), lon = Double.Parse(m.Groups(2).Value, Inv)
            If lat = 0 AndAlso lon = 0 Then Continue For
            If GeoPoint.Valid(lat, lon) Then Return New GeoPoint(lat, lon)
        Next
        Return Nothing
    End Function

    Public Function FromText(input As String) As GeoPoint
        Dim s = input.ToUpperInvariant()
        s = Regex.Replace(s, "[′’‘´]", "'")
        s = Regex.Replace(s, "[″”“]", """").Replace("''", """")
        s = s.Replace("º", "°").Replace("˚", "°").Replace("−", "-")
        ' Greek initials: Β(όρειο) Ν(ότιο) Α(νατολικό) Δ(υτικό)
        s = s.Replace("Β", "N").Replace("Ν", "S").Replace("Α", "E").Replace("Δ", "W")
        s = s.Replace("NORTH", "N").Replace("SOUTH", "S").Replace("EAST", "E").Replace("WEST", "W")
        ' words are not coordinates ("Section 9, 15 Main St")
        If Regex.IsMatch(s, "\p{L}{2,}") Then Return Nothing
        ' decimal commas: "37,9755 23,7348" or "37,9755; 23,7348" or "37,9755, 23,7348"
        If Not s.Contains("."c) AndAlso Regex.IsMatch(s, "^\s*-?\d+,\d+\s*°?\s*(,\s+|[;\s/|])\s*-?\d+,\d+\s*°?\s*$") Then s = Regex.Replace(s, "(\d),(\d)", "$1.$2")

        Dim tokens = Regex.Matches(s, "[NSEW]|-?\d+(?:\.\d+)?").Select(Function(x) x.Value).ToList()
        If tokens.Count < 2 OrElse tokens.Count > 8 Then Return Nothing
        Dim isLetter = Function(t As String) t.Length = 1 AndAlso "NSEW".Contains(t)
        Dim groups As New List(Of (Letter As String, Nums As List(Of Double)))
        Dim letters = tokens.Where(isLetter).Count()
        If letters = 0 Then
            If tokens.Count Mod 2 <> 0 Then Return Nothing
            Dim nums = tokens.Select(Function(t) Double.Parse(t, Inv)).ToList()
            Dim half = nums.Count \ 2
            groups.Add(("", nums.GetRange(0, half)))
            groups.Add(("", nums.GetRange(half, half)))
        Else
            If letters <> 2 Then Return Nothing
            Dim prefix = isLetter(tokens(0))
            Dim cur As New List(Of Double), letter = ""
            For Each t In tokens
                If isLetter(t) Then
                    If prefix Then
                        If letter <> "" Then groups.Add((letter, cur)) : cur = New List(Of Double)
                        letter = t
                    Else
                        groups.Add((t, cur)) : cur = New List(Of Double)
                    End If
                Else
                    cur.Add(Double.Parse(t, Inv))
                End If
            Next
            If prefix Then groups.Add((letter, cur))
            If groups.Count <> 2 Then Return Nothing
        End If

        Dim a = Value(groups(0).Letter, groups(0).Nums), b = Value(groups(1).Letter, groups(1).Nums)
        If a Is Nothing OrElse b Is Nothing Then Return Nothing
        Dim la = groups(0).Letter, lb = groups(1).Letter
        If la <> "" AndAlso "EW".Contains(la) Then
            If "EW".Contains(lb) Then Return Nothing
            Dim t = a : a = b : b = t
        ElseIf la <> "" AndAlso "NS".Contains(lb) Then
            Return Nothing
        End If
        If Not GeoPoint.Valid(a.Value, b.Value) OrElse (a.Value = 0 AndAlso b.Value = 0) Then Return Nothing
        Return New GeoPoint(a.Value, b.Value)
    End Function

    Private Function Value(letter As String, n As List(Of Double)) As Double?
        If n.Count = 0 OrElse n.Count > 3 Then Return Nothing
        Dim m = If(n.Count > 1, n(1), 0), sec = If(n.Count > 2, n(2), 0)
        If m >= 60 OrElse sec >= 60 OrElse m < 0 OrElse sec < 0 Then Return Nothing
        Dim neg = n(0) < 0 OrElse letter = "S" OrElse letter = "W"
        Dim v = Math.Abs(n(0)) + m / 60 + sec / 3600
        Return If(neg, -v, v)
    End Function

    Public Function Format(p As GeoPoint) As String
        Return String.Format(Inv, "{0:0.000000}, {1:0.000000}", p.Lat, p.Lon)
    End Function

    Public Function FormatDms(p As GeoPoint) As String
        Return Dms(p.Lat, "N", "S") & "  " & Dms(p.Lon, "E", "W")
    End Function

    Private Function Dms(v As Double, pos As String, neg As String) As String
        ' round first, so 59.96" becomes the next minute and never 60.0"
        Dim t = CLng(Math.Round(Math.Abs(v) * 36000))
        Return String.Format(Inv, "{0}°{1:00}'{2:00}.{3}""{4}", t \ 36000, t \ 600 Mod 60, t \ 10 Mod 60, t Mod 10, If(v >= 0, pos, neg))
    End Function
End Module
