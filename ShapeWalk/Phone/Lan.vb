Option Strict On
Imports System.Collections.Generic
Imports System.Linq
Imports System.Net
Imports System.Net.NetworkInformation
Imports System.Net.Sockets

Namespace Phone

    ''' <summary>The networks this PC is on. ShapeWalk talks only to devices on them.</summary>
    Public Module Lan
        Public Structure Subnet
            Public Ip As IPAddress
            Public Mask As IPAddress
            Public Broadcast As IPAddress
            Public Gateway As IPAddress
        End Structure

        ''' <summary>Tests run on one machine.</summary>
        Public Property AllowLoopback As Boolean

        Public Function Nets() As List(Of Subnet)
            Dim list As New List(Of Subnet)
            Try
                For Each ni As NetworkInterface In NetworkInterface.GetAllNetworkInterfaces()
                    If ni.OperationalStatus <> OperationalStatus.Up OrElse ni.NetworkInterfaceType = NetworkInterfaceType.Loopback Then Continue For
                    Dim p As IPInterfaceProperties = ni.GetIPProperties()
                    Dim gw As IPAddress = p.GatewayAddresses.Select(Function(g) g.Address).FirstOrDefault(Function(a) a.AddressFamily = AddressFamily.InterNetwork AndAlso Not a.Equals(IPAddress.Any))
                    For Each u In p.UnicastAddresses
                        If u.Address.AddressFamily <> AddressFamily.InterNetwork OrElse u.IPv4Mask Is Nothing Then Continue For
                        Dim a As Byte() = u.Address.GetAddressBytes(), m As Byte() = u.IPv4Mask.GetAddressBytes()
                        If m.All(Function(x) x = 0) Then Continue For
                        Dim b As Byte() = a.Select(Function(x, i) CByte(x Or (Not m(i)))).ToArray()
                        list.Add(New Subnet With {.Ip = u.Address, .Mask = u.IPv4Mask, .Broadcast = New IPAddress(b), .Gateway = gw})
                    Next
                Next
            Catch ex As NetworkInformationException
                Log.Write("The networks could not be read", ex)
            End Try
            ' networks with a router first: that is where the phone usually is
            Return list.OrderBy(Function(n) If(n.Gateway Is Nothing, 1, 0)).ToList()
        End Function

        ''' <summary>Is this address on a local network? Connections from the internet are dropped before anything is read.</summary>
        Public Function IsLocal(ip As IPAddress) As Boolean
            If ip.IsIPv4MappedToIPv6 Then ip = ip.MapToIPv4()
            If ip.AddressFamily <> AddressFamily.InterNetwork Then Return False
            If IPAddress.IsLoopback(ip) Then Return AllowLoopback
            Dim b As Byte() = ip.GetAddressBytes()
            If b(0) = 10 OrElse (b(0) = 172 AndAlso (b(1) And &HF0) = 16) OrElse (b(0) = 192 AndAlso b(1) = 168) OrElse (b(0) = 169 AndAlso b(1) = 254) Then Return True
            Return Nets().Any(Function(n)
                                  Dim m As Byte() = n.Mask.GetAddressBytes(), a As Byte() = n.Ip.GetAddressBytes()
                                  Return m(0) = 255 AndAlso Enumerable.Range(0, 4).All(Function(i) (a(i) And m(i)) = (b(i) And m(i)))
                              End Function)
        End Function

        Public Function IsLocal(ip As String) As Boolean
            Dim a As IPAddress = Nothing
            Return IPAddress.TryParse(ip, a) AndAlso IsLocal(a)
        End Function
    End Module

End Namespace
