Option Strict On
Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Text

Namespace Phone

    ''' <summary>File and device names that come from another device are never trusted as they are.</summary>
    Public Module Names
        Public Const MaxPath As Integer = 1024
        Public Const MaxDepth As Integer = 64
        Private ReadOnly Reserved As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
            "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$"}

        ''' <summary>Turns a received path (parts separated by /) into safe folder and file names. Nothing = refuse it.</summary>
        Public Function SafeParts(path As String) As String()
            If String.IsNullOrEmpty(path) OrElse path.Length > MaxPath Then Return Nothing
            Dim parts As String() = path.Split("/"c)
            If parts.Length > MaxDepth Then Return Nothing
            For i As Integer = 0 To parts.Length - 1
                If parts(i) = "" OrElse parts(i) = "." OrElse parts(i) = ".." Then Return Nothing
                parts(i) = SafeName(parts(i))
            Next
            Return parts
        End Function

        ''' <summary>One name that Windows accepts, with nothing hidden in it (no drive, stream, device or text-direction tricks).</summary>
        Public Function SafeName(name As String) As String
            Dim sb As New StringBuilder()
            For Each r As Rune In name.EnumerateRunes()
                Dim cat As UnicodeCategory = Rune.GetUnicodeCategory(r)
                If cat = UnicodeCategory.Control OrElse r.Value = &HFFFD OrElse IsDirectionMark(r.Value) Then Continue For
                If r.Value < 128 AndAlso "<>:""/\|?*".Contains(ChrW(r.Value)) Then sb.Append("_"c) Else sb.Append(r.ToString())
            Next
            Dim s As String = sb.ToString().TrimEnd("."c, " "c).TrimStart(" "c)
            If s = "" Then s = "_"
            Dim stem As String = s.Split("."c)(0).TrimEnd(" "c)
            If Reserved.Contains(stem) OrElse IsPortName(stem) Then s = "_" & s
            If s.Length > 200 Then
                Dim ext As String = Path.GetExtension(s)
                If ext.Length > 20 Then ext = ""
                Dim cut As Integer = 200 - ext.Length
                If Char.IsHighSurrogate(s(cut - 1)) Then cut -= 1
                s = s.Substring(0, cut).TrimEnd("."c, " "c) & ext
            End If
            Return s
        End Function

        Private Function IsPortName(stem As String) As Boolean
            Return stem.Length = 4 AndAlso (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) OrElse stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) AndAlso
                "0123456789¹²³".Contains(stem(3))
        End Function

        ''' <summary>Characters that turn the text around, so "photo[mark]gpj.exe" would look like a picture.</summary>
        Private Function IsDirectionMark(v As Integer) As Boolean
            Return (v >= &H200E AndAlso v <= &H200F) OrElse (v >= &H202A AndAlso v <= &H202E) OrElse (v >= &H2066 AndAlso v <= &H2069) OrElse v = &H61C
        End Function

        ''' <summary>The name of another device, for the screen.</summary>
        Public Function DeviceName(name As String) As String
            Dim sb As New StringBuilder()
            For Each r As Rune In If(name, "").EnumerateRunes()
                Dim cat As UnicodeCategory = Rune.GetUnicodeCategory(r)
                If cat = UnicodeCategory.Control OrElse cat = UnicodeCategory.LineSeparator OrElse cat = UnicodeCategory.ParagraphSeparator OrElse IsDirectionMark(r.Value) Then Continue For
                If sb.Length + r.Utf16SequenceLength > 40 Then Exit For
                sb.Append(r.ToString())
            Next
            Dim s As String = sb.ToString().Trim()
            Return If(s = "", "?", s)
        End Function

        Private ReadOnly RunsCode As String() = (
            "exe com scr pif cpl msi msix msixbundle appx appxbundle appinstaller msp mst bat cmd ps1 psm1 psd1 vbs vbe js jse wsf wsh hta jar lnk url website reg inf " &
            "dll sys ocx iso img vhd vhdx one chm hlp msc gadget application xll xlam docm dotm xlsm xltm pptm potm ppam ppsm sldm library-ms search-ms settingcontent-ms diagcab").Split(" "c)

        ''' <summary>Windows should ask before this file runs.</summary>
        Public Function CanRunCode(fileName As String) As Boolean
            Return RunsCode.Contains(Path.GetExtension(fileName).TrimStart("."c).ToLowerInvariant())
        End Function

        Public Function Size(bytes As Long) As String
            Dim v As Double = bytes
            For Each u In {"B", "KB", "MB", "GB"}
                If v < 1000 Then Return If(u = "B" OrElse v >= 100, v.ToString("0"), v.ToString("0.#")) & " " & u
                v /= 1024
            Next
            Return v.ToString("0.##") & " TB"
        End Function
    End Module

End Namespace
