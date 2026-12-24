Imports System.Text.RegularExpressions

''' <summary>The parts of the self-update that can be tested: version numbers and checksum files.</summary>
Public Module UpdateLogic
    Public Function ParseVersion(text As String) As Version
        Dim m = Regex.Match(If(text, ""), "(\d{1,6})\.(\d{1,6})(?:\.(\d{1,6}))?")
        If Not m.Success Then Return Nothing
        Return New Version(Integer.Parse(m.Groups(1).Value), Integer.Parse(m.Groups(2).Value), If(m.Groups(3).Success, Integer.Parse(m.Groups(3).Value), 0))
    End Function

    Public Function IsNewer(latest As Version, current As Version) As Boolean
        Return latest IsNot Nothing AndAlso latest > New Version(current.Major, current.Minor, Math.Max(0, current.Build))
    End Function

    Public Function HashFromSums(sums As String, fileName As String) As String
        For Each line In If(sums, "").Split({vbLf, vbCr}, StringSplitOptions.RemoveEmptyEntries)
            Dim m = Regex.Match(line.Trim(), "^([0-9a-fA-F]{64})\s+\*?(.+)$")
            If m.Success AndAlso m.Groups(2).Value.Trim().Equals(fileName, StringComparison.OrdinalIgnoreCase) Then Return m.Groups(1).Value.ToLowerInvariant()
        Next
        Return ""
    End Function
End Module
