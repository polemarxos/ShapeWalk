Imports System.ComponentModel
Imports System.IO
Imports Microsoft.Win32

''' <summary>Windows Firewall: may the phone reach ShapeWalk? Nothing changes unless the user presses Allow.</summary>
Public Module FirewallRules
    Public Enum FirewallState
        Unknown
        NoRule
        Allowed
        Blocked
    End Enum

    ''' <summary>What Windows Firewall says about this exe. A Block rule wins over every Allow rule.</summary>
    Public Function Firewall() As FirewallState
        Try
            Dim allowed As Boolean = False
            Using k As RegistryKey = Registry.LocalMachine.OpenSubKey("SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules")
                If k Is Nothing Then Return FirewallState.Unknown
                For Each n In k.GetValueNames()
                    Dim r As String = TryCast(k.GetValue(n), String)
                    If r Is Nothing OrElse Not r.Contains("|Dir=In|") OrElse Not r.Contains("|Active=TRUE|") Then Continue For
                    Dim i As Integer = r.IndexOf("|App=", StringComparison.OrdinalIgnoreCase)
                    If i < 0 Then Continue For
                    Dim app As String = Environment.ExpandEnvironmentVariables(r.Substring(i + 5, r.IndexOf("|"c, i + 5) - i - 5))
                    If Not app.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) Then Continue For
                    If r.Contains("|Action=Block|") Then Return FirewallState.Blocked
                    If r.Contains("|Action=Allow|") Then allowed = True
                Next
            End Using
            Return If(allowed, FirewallState.Allowed, FirewallState.NoRule)
        Catch ex As Exception When TypeOf ex Is Security.SecurityException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException
            Return FirewallState.Unknown
        End Try
    End Function

    ''' <summary>Windows asks for an administrator; then this exe runs once with --allow-firewall.</summary>
    Public Function AskForFirewall() As Boolean
        Try
            Using p As Process = Process.Start(New ProcessStartInfo(Environment.ProcessPath, "--allow-firewall") With {.UseShellExecute = True, .Verb = "runas"})
                p.WaitForExit(30000)
                Return p.HasExited AndAlso p.ExitCode = 0
            End Using
        Catch ex As Win32Exception        ' the user said no
            Return False
        End Try
    End Function

    ''' <summary>The administrator part: this exe may be reached from the local network only.</summary>
    Public Function AllowFirewall() As Integer
        Netsh("delete", "rule", "name=all", "dir=in", "program=" & Environment.ProcessPath)
        Return Netsh("add", "rule", "name=ShapeWalk", "dir=in", "action=allow", "program=" & Environment.ProcessPath, "remoteip=localsubnet", "profile=any", "enable=yes")
    End Function

    Private Function Netsh(ParamArray args As String()) As Integer
        Dim psi As New ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe")) With {.UseShellExecute = False, .CreateNoWindow = True}
        For Each a In {"advfirewall", "firewall"}
            psi.ArgumentList.Add(a)
        Next
        For Each a In args
            psi.ArgumentList.Add(a)
        Next
        Using p As Process = Process.Start(psi)
            p.WaitForExit()
            Return p.ExitCode
        End Using
    End Function
End Module
