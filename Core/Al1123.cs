using System.Buffers.Binary;

namespace CodeControl.IOLink;

public record Channel(int Number, byte Pqi, byte Extended, int? Vendor, int? Device, byte[] Data)
{
    public string Name => $"X{Number:00}";
    public string State => (Pqi & 1)==0 ? "Modo não IOL" : (Pqi & 2)!=0 ? "Sem sensor" :
        (Pqi & 4)!=0 ? "Dados inválidos" : (Pqi & 0x78)!=0 ? "Incompatível" :
        (Pqi & 128)!=0 ? "Diagnóstico" : "Válido";
    public bool Valid => (Pqi & 0x7f)==1;
    public bool IsTn2511 => Vendor==310 && Device==582;
    // Apenas para exibição. Não usar em controle, histórico ou alarmes.
    public double? DiagnosticTemperature => Pqi==0x05 && Extended==0 ? DecodeTemperature() : null;
    public double? Temperature => Valid ? DecodeTemperature() : null;
    private double? DecodeTemperature()
    {
        if(!IsTn2511 || Data.Length<2) return null;
        int raw=BinaryPrimitives.ReadInt16BigEndian(Data) >> 2;
        return raw is >=-500 and <=1500 ? raw/10.0 : null;
    }
    public string Flags => $"{Pqi:X2} {Extended:X2}";
    public string Hex => BitConverter.ToString(Data).Replace('-', ' ');

    public double Measure(int offset, int bit, int size, bool signed, bool little, double factor, double shift)
    {
        if (!Valid) throw new InvalidOperationException("Dados de processo indisponíveis");
        if (bit is <0 or >7 || size is <1 or >32 || offset<0 || offset>Data.Length-(bit+size+7)/8)
            throw new ArgumentException("Campo fora da área da porta");
        int count=(bit+size+7)/8;
        long word=0;
        for(int i=0;i<count;i++) word=(word<<8)|Data[offset+(little?count-1-i:i)];
        word=(word>>bit)&((1L<<size)-1);
        if(signed && word>=(1L<<(size-1))) word-=1L<<size;
        var value=word*factor+shift;
        return double.IsFinite(value)?value:throw new ArgumentException("Escala inválida");
    }
}

public static class Al1123
{
    public static Channel[] Decode(int instance, byte[] bytes)
    {
        var (start,step,header)=instance switch {
            100=>(46,18,190),101=>(46,2,62),102=>(4,2,20),
            _=>throw new ArgumentException("Assembly de entrada desconhecido") };
        int n=(bytes.Length-header)/8;
        if(n is not (2 or 4 or 8 or 16 or 32) || header+n*8!=bytes.Length)
            throw new InvalidDataException($"Assembly {instance}: tamanho inesperado ({bytes.Length} bytes). Confira firmware e mapeamento.");
        var ports=new Channel[8];
        for(int i=0;i<8;i++){
            int p=start+step*i, d=header+n*i;
            bool identity=instance==100 && (bytes[p]&3)==1;
            ports[i]=new(i+1,bytes[p],bytes[p+1],
                identity?BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(p+2)):null,
                identity?bytes[p+4]|bytes[p+5]<<8|bytes[p+6]<<16:null,bytes[d..(d+n)]);
        }
        return ports;
    }

    public static Channel[] Demo(int tick)
    {
        var data=new byte[222];
        for(int i=0;i<8;i++){
            int p=46+i*18;
            data[p]=(byte)(i<3?1:i==3?5:3);
            if(i>=4) continue;
            data[p+2]=54; data[p+3]=1; data[p+4]=(byte)(10+i);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(190+i*4),(ushort)(200+i*100+tick%40));
        }
        data[50]=0x46; data[51]=2;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(190),(ushort)((225+tick%40)<<2));
        // X04 reproduz o quadro 05 00 / 06 18 observado na bancada.
        data[104]=0x46; data[105]=2;
        data[202]=6; data[203]=0x18;
        return Decode(100,data);
    }
}