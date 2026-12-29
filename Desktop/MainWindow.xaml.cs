using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using System.Net.Sockets;
using System.Windows;
using System.Net;
using System.IO;
using System.Globalization;
using System.Windows.Threading;
using System.Diagnostics;

namespace CodeControl.IOLink.Desktop;

public partial class MainWindow : Window
{
    [STAThread] public static void Main()=>new Application().Run(new MainWindow());
    readonly Queue<string> lines=new();
    CancellationTokenSource? active;
    public MainWindow()
    {
        InitializeComponent();
        for(int i=0;i<8;i++)
        {
            int index=i;
            var button=new Button{Margin=new Thickness(5), Template=(ControlTemplate)Resources["Tile"],
                ContentTemplate=(DataTemplate)Resources["ChannelView"]};
            AutomationProperties.SetAutomationId(button,$"Port{i+1}");
            button.Click+=(_,_)=>SelectPort(index);
            Cards.Children.Add(button);
        }
        SizeChanged+=(_,_)=>Cards.Columns=ActualWidth<1060?3:4;
        Render(null);
        Closing+=(_,e)=>{
            if(active==null)return;
            e.Cancel=true;
            closing=true;
            active.Cancel();
        };
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};
        timer.Tick+=(_,_)=>PreviewValue();
        timer.Start();
        Closed+=(_,_)=>timer.Stop();
    }

    void Record(string text)
    {
        lines.Enqueue($"{DateTime.Now:HH:mm:ss.fff}  {text}");
        if(lines.Count>300) lines.Dequeue();
        Log.Text=string.Join(Environment.NewLine,lines.TakeLast(10));
        Log.ScrollToEnd();
    }
    void Export(object sender,RoutedEventArgs e)
    {
        var save=new Microsoft.Win32.SaveFileDialog{FileName="IO-Link.log",Filter="Diagnóstico|*.log"};
        if(save.ShowDialog()==true)
            try{ File.WriteAllLines(save.FileName,lines); }
            catch(Exception ex){MessageBox.Show(ex.Message);}
    }
    void Disconnect(object sender,RoutedEventArgs e)=>active?.Cancel();
    async void Start(object sender,RoutedEventArgs e)
    {
        if(active!=null)return;
        bool demo=sender==Demo;
        using var stop=new CancellationTokenSource();
        active=stop;
        Config.IsEnabled=Connect.IsEnabled=Demo.IsEnabled=false;
        Stop.IsEnabled=true;
        int count=0, failures=0, errors=0;
        try
        {
            int period=int.Parse(Period.Text), timeout=int.Parse(TimeoutBox.Text);
            if(period is <250 or >60000 || timeout is <4 or >15)
                throw new ArgumentException("Ciclo de 250 a 60000 ms e timeout de 4 a 15 s");
            var ip=demo?IPAddress.Loopback:IPAddress.Parse(Ip.Text.Trim());
            int port=demo?44818:int.Parse(Port.Text);
            if(port is <1 or >65535)throw new ArgumentException("Porta TCP inválida");
            byte assembly=(byte)(100+AssemblyId.SelectedIndex);
            while(true)
            {
                stop.Token.ThrowIfCancellationRequested();
                var reader=new Reader{TimeoutSeconds=timeout};
                reader.Trace+=Record;
                try
                {
                    await using(reader)
                    {
                        string name="SIMULAÇÃO · Assembly 100";
                        if(!demo)
                        {
                            Status.Text=$"Conectando a {ip}…";
                            Record(Status.Text);
                            name=await reader.ConnectAsync(ip,port,stop.Token);
                            Record("Identidade: "+name);
                            await reader.VerifyAl1123Async(stop.Token);
                            name=$"AL1123  /  {ip}  /  Assembly {assembly}";
                        }
                        while(true)
                        {
                            var watch=Stopwatch.StartNew();
                            var values=demo?Al1123.Demo(count):await reader.ReadAsync(assembly,stop.Token);
                            failures=0;
                            Status.Text=$"{name}    •    {++count} leituras    •    {errors} falhas    •    {watch.ElapsedMilliseconds} ms    •    {values[0].Data.Length} bytes/porta    •    {DateTime.Now:HH:mm:ss}";
                            Render(values);
                            await Task.Delay(period,stop.Token);
                        }
                    }
                }
                catch(Exception ex) when(ex is IOException or SocketException or OperationCanceledException)
                {
                    stop.Token.ThrowIfCancellationRequested();
                    Render(null);
                    errors++;
                    var detail=ex is OperationCanceledException?"Tempo de resposta esgotado":ex.Message;
                    Status.Text=reader.Stage+" · "+detail;
                    Record(Status.Text);
                    if(AutoRetry.IsChecked!=true)return;
                    var seconds=Reader.RetrySeconds(++failures);
                    Status.Text+=$" · Nova tentativa em {seconds} s";
                    await Task.Delay(seconds*1000,stop.Token);
                    if(AutoRetry.IsChecked!=true){Status.Text="Reconexão cancelada";return;}
                }
            }
        }
        catch(OperationCanceledException){Status.Text="Desconectado";}
        catch(Exception ex){Status.Text="Leitura interrompida · "+ex.Message;}
        finally
        {
            Record(Status.Text);
            Render(null);
            active=null;
            Stop.IsEnabled=false;
            Config.IsEnabled=Connect.IsEnabled=Demo.IsEnabled=true;
            if(closing) _=Dispatcher.InvokeAsync(Close);
        }
    }

    bool closing;
    int selected;
    Channel[]? snapshot;
    record Conversion(string Offset,string Bit,string Size,bool Signed,int Order,string Scale,string Shift,string Unit);
    readonly Conversion?[] settings=new Conversion?[8];
    void SelectPort(int index)
    {
        settings[selected]=new(Offset.Text,Bit.Text,Size.Text,Signed.IsChecked==true,Order.SelectedIndex,Scale.Text,Shift.Text,Unit.Text);
        selected=index;
        var s=settings[index]??new("0","0","16",false,0,"1","0","");
        Offset.Text=s.Offset;Bit.Text=s.Bit;Size.Text=s.Size;Signed.IsChecked=s.Signed;
        Order.SelectedIndex=s.Order;Scale.Text=s.Scale;Shift.Text=s.Shift;Unit.Text=s.Unit;
        Render(snapshot);
    }

    static string Degrees(double t)=>t.ToString("F1",CultureInfo.GetCultureInfo("pt-BR"))+" °C";
    void Render(Channel[]? values)
    {
        snapshot=values;
        Totals.Text=values==null?"8 canais   /   Sem aquisição":$"8 canais   /   {values.Count(c=>c.Valid)} com dados válidos";
        for(int i=0;i<8;i++)
        {
            var ch=values?[i];
            bool empty=ch==null || (ch.Pqi&3)!=1;
            bool warning=!empty && (!ch!.Valid || ch.Pqi!=1 || (ch.IsTn2511 && ch.Temperature==null));
            string state=ch?.State??"Offline";
            if(ch is {IsTn2511:true,Valid:true,Temperature:null})state="Fora da faixa";
            string model=empty?"—":ch!.IsTn2511?"IFM TN2511 · Temperatura":"IO-Link · dados brutos";
            if(ch?.DiagnosticTemperature!=null)model="TN2511 · Só diagnóstico";
            string reading=(ch?.Temperature ?? ch?.DiagnosticTemperature) is double t?Degrees(t):ch?.Valid==true && !ch.IsTn2511?
                Convert.ToHexString(ch.Data.AsSpan(0,Math.Min(4,ch.Data.Length)))+(ch.Data.Length>4?"…":""):"—";
            string summary=ch==null?"Aguardando conexão":$"PQI {ch.Pqi:X2}   ·   VID {ch.Vendor?.ToString()??"—"}   ·   DID {ch.Device?.ToString()??"—"}";
            var b=(Button)Cards.Children[i];
            b.BorderBrush=i==selected?Brushes.RoyalBlue:Brushes.Transparent;
            b.Content=new {PortName=$"X{i+1:00}",Model=model,Reading=reading,Summary=summary,State=state,
                Ink=empty?"#546B80":warning?"#9A4806":"#007463",Tint=empty?"#EEF2F6":warning?"#FFF0D7":"#D9F7ED"};
            AutomationProperties.SetName(b,$"X{i+1:00} {model} {state} {reading}");
        }
        PreviewValue();
    }
    static double Number(string s)=>double.Parse(s.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture);
    void PreviewValue()
    {
        Manual.Text=Raw.Text="";
        if(snapshot?[selected] is not Channel ch){Result.Text=$"X{selected+1:00}   /   Sem dados";return;}
        Result.Text=$"{ch.Name}   /   {ch.State}   ·   PQI {ch.Flags}   ·   {ch.Data.Length} bytes";
        Raw.Text="HEX   "+ch.Hex+"\nBIN   "+string.Join(" ",ch.Data.Select(b=>Convert.ToString(b,2).PadLeft(8,'0')));
        if(ch.DiagnosticTemperature is double diagnostic)
        {
            Result.Text=$"{ch.Name}   /   {Degrees(diagnostic)}   ·   PQI 05   ·   Dados inválidos";
            Manual.Text="Somente diagnóstico. O valor pode estar desatualizado.";
            return;
        }
        if(!ch.Valid){Manual.Text="Conversão suspensa · "+ch.State;return;}
        try
        {
            var value=ch.Measure(int.Parse(Offset.Text),int.Parse(Bit.Text),int.Parse(Size.Text),
                Signed.IsChecked==true,Order.SelectedIndex==1,Number(Scale.Text),Number(Shift.Text));
            Manual.Text=$"Manual   {value:G9} {Unit.Text}";
        }
        catch(Exception ex){Manual.Text=ex.Message;}
    }
}