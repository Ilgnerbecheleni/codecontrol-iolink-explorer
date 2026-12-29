using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace CodeControl.IOLink;

// Um único consumidor por sessão. Sem Forward Open, escrita ou configuração.
public sealed class Reader : IDisposable, IAsyncDisposable
{
    readonly TcpClient client = new(){NoDelay=true};
    uint session;
    ulong sequence;
    public event Action<string>? Trace;
    public string Stage { get; private set; }="Conexão TCP";
    public string Progress { get; private set; }="Abertura TCP";
    public int TimeoutSeconds { get; set; }=8;
    public void Dispose()=>client.Dispose();

    public async ValueTask DisposeAsync()
    {
        try
        {
            if(session==0 || !client.Connected) return;
            byte[] close=new byte[24];
            WriteUInt16LittleEndian(close,0x66);
            WriteUInt32LittleEndian(close.AsSpan(4),session);
            session=0;
            using var limit=new CancellationTokenSource(1000);
            await client.GetStream().WriteAsync(close,limit.Token);
            Trace?.Invoke("TX UnRegisterSession "+Convert.ToHexString(close));
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException or SocketException or OperationCanceledException)
        { Trace?.Invoke("Encerramento TCP: "+ex.Message); }
        finally { client.Dispose(); }
    }

    public async Task<string> ConnectAsync(IPAddress ip,int port,CancellationToken token)
    {
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            limit.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
            await client.ConnectAsync(ip,port,limit.Token);
        }
        Trace?.Invoke($"TCP estabelecido · {client.Client.LocalEndPoint} → {client.Client.RemoteEndPoint}");
        Stage="RegisterSession";
        var registration=await Exchange(0x65,new byte[]{1,0,0,0},token);
        if(session==0 || !registration.SequenceEqual(new byte[]{1,0,0,0}))
            throw new InvalidDataException("Registro de sessão inválido");
        var name=await Get(1,1,7,token);
        if(name.Length<2 || name[0]!=name.Length-1) throw new InvalidDataException("Identidade CIP inválida");
        return Encoding.ASCII.GetString(name,1,name[0]).TrimEnd('\0',' ');
    }

    // Identity Object do mestre (não confundir com VID/DID dos sensores).
    public async Task VerifyAl1123Async(CancellationToken token)
    {
        async Task<ushort> Attribute(byte id)
        {
            var bytes=await Get(1,1,id,token);
            if(bytes.Length!=2) throw new InvalidDataException($"Identidade CIP: atributo {id} inválido");
            return ReadUInt16LittleEndian(bytes);
        }
        var vendor=await Attribute(1);
        var product=await Attribute(3);
        Trace?.Invoke($"Mestre CIP · Vendor ID {vendor} · Product Code {product}");
        if(vendor!=322 || product!=1123)
            throw new InvalidDataException($"Mestre incompatível: Vendor ID {vendor}, Product Code {product}. Esperado 322/1123.");
    }

    public async Task<Channel[]> ReadAsync(byte instance,CancellationToken token)
    {
        if(instance is not (100 or 101 or 102)) throw new ArgumentOutOfRangeException(nameof(instance));
        return Al1123.Decode(instance,await Get(4,instance,3,token));
    }

    async Task<byte[]> Get(byte cls,byte instance,byte attr,CancellationToken token)
    {
        Stage=cls==1?$"Identidade CIP · atributo {attr}":$"Assembly {instance}";
        byte[] cpf=[0,0,0,0,2,0,2,0,0,0,0,0,0xb2,0,8,0,0x0e,3,0x20,cls,0x24,instance,0x30,attr];
        var b=await Exchange(0x6f,cpf,token);
        if(b.Length<20 || ReadUInt16LittleEndian(b.AsSpan(6))!=2 || ReadUInt32LittleEndian(b.AsSpan(8))!=0 ||
            ReadUInt16LittleEndian(b.AsSpan(12))!=0xb2 || ReadUInt16LittleEndian(b.AsSpan(14))!=b.Length-16 ||
            b[16]!=0x8e || 20+2*b[19]>b.Length) throw new InvalidDataException("Resposta CPF/CIP inválida");
        if(b[18]!=0) throw new InvalidDataException($"CIP 0x{b[18]:X2} · classe {cls}, instância {instance}, atributo {attr}");
        return b[(20+2*b[19])..];
    }

    async Task<byte[]> Exchange(ushort command,byte[] payload,CancellationToken token)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
        token=deadline.Token;
        var stream=client.GetStream();
        var tx=new byte[24+payload.Length];
        WriteUInt16LittleEndian(tx,command);
        WriteUInt16LittleEndian(tx.AsSpan(2),(ushort)payload.Length);
        WriteUInt32LittleEndian(tx.AsSpan(4),session);
        WriteUInt64LittleEndian(tx.AsSpan(12),++sequence);
        payload.CopyTo(tx,24);
        Progress="Envio TCP";
        await stream.WriteAsync(tx,token);
        Trace?.Invoke("TX "+Convert.ToHexString(tx));
        byte[] head=new byte[24];
        async Task Receive(byte[] block,string part)
        {
            int done=0;
            while(done<block.Length)
            {
                Progress=$"{part} RX {done}/{block.Length} bytes";
                int n=await stream.ReadAsync(block.AsMemory(done),token);
                if(n==0) throw new EndOfStreamException("TCP encerrado pelo par");
                done+=n;
            }
        }
        await Receive(head,"Cabeçalho");
        int len=ReadUInt16LittleEndian(head.AsSpan(2));
        if(len>2048) throw new InvalidDataException("Resposta acima do limite");
        byte[] data=new byte[len];
        await Receive(data,"Corpo");
        Progress="Resposta recebida";
        Trace?.Invoke("RX "+Convert.ToHexString(head)+Convert.ToHexString(data));
        uint status=ReadUInt32LittleEndian(head.AsSpan(8)), handle=ReadUInt32LittleEndian(head.AsSpan(4));
        if(status!=0) throw new IOException($"Status EtherNet/IP 0x{status:X8}");
        if(ReadUInt16LittleEndian(head)!=command || ReadUInt64LittleEndian(head.AsSpan(12))!=sequence ||
           (session!=0 && handle!=session)) throw new InvalidDataException("Resposta de outra sessão ou requisição");
        session=handle;
        return data;
    }
}