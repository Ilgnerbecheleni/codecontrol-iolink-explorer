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
    for(int i=0;i<4;i++){
        byte[] head=new byte[24];
        await stream.ReadExactlyAsync(head,token);
        var request=new byte[ReadUInt16LittleEndian(head.AsSpan(2))];
        await stream.ReadExactlyAsync(request,token);
        Check(ReadUInt16LittleEndian(head)==(i==0?101:111));
        byte[] result=request;
        if(i==0) WriteUInt32LittleEndian(head.AsSpan(4),42);
        else{
            Check(ReadUInt32LittleEndian(head.AsSpan(4))==42 && request[16]==14 && request[21]==(i==1?1:100));
            byte[] data=i switch{1=>[6,65,76,49,49,50,51],2=>new byte[206],_=>[]};
            if(i==2){data[46]=1;data[48]=54;data[49]=1;data[190]=9;}
            result=[..request[..16],142,0,(byte)(i==3?5:0),0,..data];
            WriteUInt16LittleEndian(result.AsSpan(14),(ushort)(4+data.Length));
        }
        WriteUInt16LittleEndian(head.AsSpan(2),(ushort)result.Length);
        await stream.WriteAsync(head[..7],token);
        await stream.WriteAsync(head[7..],token);
        await stream.WriteAsync(result,token);
    }
}
var serving=Serve();
using var reader=new Reader();
Check(await reader.ConnectAsync(IPAddress.Loopback,((IPEndPoint)server.LocalEndpoint).Port,token)=="AL1123");
var sample=(await reader.ReadAsync(100,token))[0];
Check(sample.Valid && sample.Vendor==310 && sample.Data[0]==9);
try{await reader.ReadAsync(100,token);throw new Exception();}catch(IOException ex)when(ex.Message.Contains("0x05")){}
await serving;
Console.WriteLine("OK: 15 layouts, qualidade, conversão, sessão TCP local, erro CIP.");
