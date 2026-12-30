Option Strict On
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports ShapeWalk.Phone

Namespace Interop
    ''' <summary>dotnet Interop.dll name folder [udpPort] [loopback]. Commands on the input, events on the output, one per line.</summary>
    Public Module Program
        Private Class Yes
            Implements IQuestions
            Public Function SameCode(name As String, code As String, [stop] As CancellationToken) As Boolean Implements IQuestions.SameCode
                Say("CODE " & code)
                Return True
            End Function
            Public Function Receive(name As String, title As String, files As Integer, bytes As Long, [stop] As CancellationToken) As Boolean Implements IQuestions.Receive
                Return True
            End Function
        End Class

        Private Sub Say(s As String)
            SyncLock Console.Out
                Console.Out.WriteLine(s)
                Console.Out.Flush()
            End SyncLock
        End Sub

        Public Sub Main(args As String())
            Dim folder As String = Path.GetFullPath(args(1))
            Directory.CreateDirectory(folder)
            AppPaths.OverrideFolder = folder
            Lan.AllowLoopback = args.Contains("loopback")
            Dim s As Phone.AppSettings = Phone.AppSettings.Load(Path.Combine(folder, "settings.json"))
            s.Name = args(0)
            s.SaveFolder = Path.Combine(folder, "in")
            Dim same As Func(Of Byte(), Byte()) = Function(x) x
            Dim n As New Node(Identity.LoadOrCreate(Path.Combine(folder, "key.dat"), same, same), s, New Yes(), udpPort:=If(args.Length > 2, Integer.Parse(args(2)), Node.DefaultPort))
            AddHandler n.Paired, Sub(p) Say("PAIRED " & p.Id & " " & p.Name)
            AddHandler n.NearbyChanged, Sub() Say("NEARBY " & String.Join(",", n.NearbyList().Select(Function(x) x.Name)))
            AddHandler n.PeersChanged, Sub() Say("PEERS " & String.Join(",", s.PeerList().Select(Function(p) p.Name & "=" & n.IsOnline(p))))
            AddHandler n.TransferAdded, Sub(t)
                                            Dim last As TransferState = TransferState.Connecting
                                            AddHandler t.Changed, Sub(x)
                                                                      If x.State = last Then Return
                                                                      last = x.State
                                                                      Say(If(x.Outgoing, "OUT ", "IN ") & x.State.ToString() & " " & x.Error & " files=" & x.FilesDone & " failed=" & x.FilesFailed & " bytes=" & x.Done)
                                                                  End Sub
                                        End Sub
            n.Start()
            Say("READY " & n.Port & " " & n.Me_.Id)
            While True
                Dim l As String = Console.In.ReadLine()
                If l Is Nothing OrElse l = "quit" Then Exit While
                Dim c As String() = l.Split(" "c, 2)
                Try
                    Select Case c(0)
                        Case "visible" : n.Visible = c(1) = "on"
                        Case "qr" : Say("QR " & n.NewQr())
                        Case "pairqr" : n.PairWithQr(c(1))
                        Case "pair" : n.PairWith(n.NearbyList().First(Function(x) x.Name = c(1)))
                        Case "send" : n.Send(s.PeerList()(0), c(1).Split("|"c))
                    End Select
                Catch ex As ProtocolException
                    Say("ERROR " & ex.Code)
                Catch ex As InvalidOperationException
                    Say("ERROR notfound")
                End Try
            End While
            n.Dispose()
        End Sub
    End Module
End Namespace
