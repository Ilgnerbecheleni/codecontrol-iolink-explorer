using CodeControl.IOLink;
using System.Net;
using System.Net.Sockets;
using static System.Buffers.Binary.BinaryPrimitives;

static void Check(bool ok){if(!ok)throw new Exception("Falha no teste");}
foreach(int n in new[]{2,4,8,16,32})
foreach(var (id,h) in new[]{(100,190),(101,62),(102,20)}){
    var input=new byte[h+n*8];
    input[^1]=99;
    var ports=Al1123.Decode(id,input);
    Check(ports.Length==8 && ports[7].Data[^1]==99 && ports[0].Data.Length==n);
}
try{Al1123.Decode(100,new byte[191]);throw new Exception();}catch(InvalidDataException){}
var demo=Al1123.Demo(1);
Check(demo[0].Vendor==310 && demo[2].Device==12 && !demo[3].Valid && !demo[7].Valid);
Check(Al1123.Demo(0)[0].Temperature==22.5 && demo[0].Temperature==22.6);
var tn=demo[0] with { Data=[6,24] };
Check(demo[3].DiagnosticTemperature==39 && demo[3].Temperature==null);
foreach(byte q in new byte[]{0,1,3,7,13,133})
    Check((tn with {Pqi=q}).DiagnosticTemperature==null);
Check((tn with {Pqi=5,Device=100}).DiagnosticTemperature==null);
Check((tn with {Pqi=5,Data=[0x7f,0xe0]}).DiagnosticTemperature==null);
Check((tn with {Pqi=5,Data=[0xff,0xd8]}).DiagnosticTemperature==-1);
Check(tn.Temperature==39 && (tn with {Pqi=5}).Temperature==null);
Check((tn with {Data=[0xff,0xd8]}).Temperature==-1);
Check((tn with {Data=[0x7f,0xe0]}).Temperature==null);
var ch=demo[0] with {Data=[0xff,0xfe]};
Check(ch.Measure(0,0,16,true,false,1,0)==-2);
Check(ch.Measure(0,0,16,false,true,1,0)==65279);
Check(ch.Measure(1,1,3,false,false,2,1)==15);
using var cts=new CancellationTokenSource(10000);
var token=cts.Token;
using var server=new TcpListener(IPAddress.Loopback,0);
server.Start();
async Task Serve(){
    using var peer=await server.AcceptTcpClientAsync(token);
    var stream=peer.GetStream();
    for(int i=0;i<8;i++){
        byte[] head=new byte[24];
        await stream.ReadExactlyAsync(head,token);
        var request=new byte[ReadUInt16LittleEndian(head.AsSpan(2))];
        await stream.ReadExactlyAsync(request,token);
        Check(ReadUInt16LittleEndian(head)==(i==0?101:111));
        byte[] result=request;
        if(i==0) WriteUInt32LittleEndian(head.AsSpan(4),42);
        else{
            Check(ReadUInt32LittleEndian(head.AsSpan(4))==42 && request[16]==14 && request[21]==(i is 6 or 7?100:1) && request[23]==(i switch{1=>7,2 or 4=>1,_=>3}));
            byte[] data=i switch{1=>[30,.."IO-Link Master SL EIP 8P IP69K"u8.ToArray()],2 or 4=>[0x42,1],3=>[0x62,4],5=>[0x63,4],6=>new byte[206],_=>[]};
            if(i==6){data[46]=1;data[48]=54;data[49]=1;data[190]=9;}
            result=[..request[..16],142,0,(byte)(i==7?5:0),0,..data];
            WriteUInt16LittleEndian(result.AsSpan(14),(ushort)(4+data.Length));
        }
        WriteUInt16LittleEndian(head.AsSpan(2),(ushort)result.Length);
        await stream.WriteAsync(head[..7],token);
        await stream.WriteAsync(head[7..],token);
        await stream.WriteAsync(result,token);
    }
    var close=new byte[24];
    await stream.ReadExactlyAsync(close,token);
    Check(ReadUInt16LittleEndian(close)==102 && ReadUInt16LittleEndian(close.AsSpan(2))==0 && ReadUInt32LittleEndian(close.AsSpan(4))==42);
}
var serving=Serve();
using var reader=new Reader();
Check(await reader.ConnectAsync(IPAddress.Loopback,((IPEndPoint)server.LocalEndpoint).Port,token)=="IO-Link Master SL EIP 8P IP69K");
try{await reader.VerifyAl1123Async(token);throw new Exception("Modelo incorreto aceito");}
catch(InvalidDataException ex)when(ex.Message.Contains("1122")){}
await reader.VerifyAl1123Async(token);
var sample=(await reader.ReadAsync(100,token))[0];
Check(sample.Valid && sample.Vendor==310 && sample.Data[0]==9);
try{await reader.ReadAsync(100,token);throw new Exception();}catch(InvalidDataException ex)when(ex.Message.Contains("0x05")){}
await reader.DisposeAsync();
await serving;
var endpoint=(IPEndPoint)server.LocalEndpoint;
using(var silent=new Reader{TimeoutSeconds=1})
{
    var pending=silent.ConnectAsync(endpoint.Address,endpoint.Port,token);
    using var connection=await server.AcceptTcpClientAsync(token);
    try{await pending;throw new Exception("Timeout ausente");}
    catch(OperationCanceledException){Check(!token.IsCancellationRequested && silent.Stage=="RegisterSession" && silent.Progress.Contains("0/24"));}
}
using(var partialReader=new Reader{TimeoutSeconds=1})
{
    var pending=partialReader.ConnectAsync(endpoint.Address,endpoint.Port,token);
    using var peer=await server.AcceptTcpClientAsync(token);
    var header=new byte[28];
    await peer.GetStream().ReadExactlyAsync(header,token);
    header[4]=42;
    await peer.GetStream().WriteAsync(header.AsMemory(0,26),token);
    try{await pending;throw new Exception("Timeout parcial ausente");}
    catch(OperationCanceledException){Check(!token.IsCancellationRequested && partialReader.Progress.Contains("2/4"));}
}
await using(var repeat=new Reader())
{
    var second=Serve();
    await repeat.ConnectAsync(endpoint.Address,endpoint.Port,token);
    try{await repeat.VerifyAl1123Async(token);}catch(InvalidDataException){}
    await repeat.VerifyAl1123Async(token);
    await repeat.ReadAsync(100,token);
    try{await repeat.ReadAsync(100,token);}catch(InvalidDataException){}
    await repeat.DisposeAsync();
    await second;
}
Console.WriteLine("OK: 15 layouts, qualidade, conversão, sessão TCP local, erro CIP, TN2511, timeout, reconexão e UnRegisterSession.");
