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
        Closed+=(_,_)=>active?.Cancel();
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
        int count=0;
        try
        {
            int period=int.Parse(Period.Text);
            if(period is <250 or >60000)throw new ArgumentException("Ciclo permitido de 250 a 60000 ms");
            byte assembly=(byte)(100+AssemblyId.SelectedIndex);
            using var reader=new Reader();
            reader.Trace+=Record;
            string name="SIMULAÇÃO · Assembly 100";
            if(!demo)
            {
                Status.Text="Conectando…";
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(4000);
                name=await reader.ConnectAsync(IPAddress.Parse(Ip.Text.Trim()),int.Parse(Port.Text),deadline.Token);
                Record("Identidade: "+name);
                if(!name.Contains("AL1123",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Identidade inesperada: "+name+". Verifique o modelo antes de interpretar dados.");
                name+=$" · Assembly {assembly}";
            }
            while(true)
            {
                var watch=Stopwatch.StartNew();
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(3000);
                var values=demo?Al1123.Demo(count):await reader.ReadAsync(assembly,deadline.Token);
                int index=Math.Max(Ports.SelectedIndex,0);
                Ports.ItemsSource=values;
                Ports.SelectedIndex=index;
                Status.Text=$"{name}    •    {++count} leituras    •    {watch.ElapsedMilliseconds} ms    •    {values[0].Data.Length} bytes/porta    •    {DateTime.Now:HH:mm:ss}";
                await Task.Delay(period,stop.Token);
            }
        }
        catch(OperationCanceledException){Status.Text=stop.IsCancellationRequested?"Desconectado":"Tempo de resposta esgotado";}
        catch(Exception ex){Status.Text="Leitura interrompida · "+ex.Message;}
        finally
        {
            Record(Status.Text);
            Ports.ItemsSource=null;
            PreviewValue();
            active=null;
            Stop.IsEnabled=false;
            Config.IsEnabled=Connect.IsEnabled=Demo.IsEnabled=true;
        }
    }

    static double Number(string s)=>double.Parse(s.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture);
    void PreviewValue()
    {
        Raw.Text="";
        if(Ports.SelectedItem is not Channel ch){Result.Text="Selecione uma porta";return;}
        Raw.Text=string.Join(" ",ch.Data.Select(b=>Convert.ToString(b,2).PadLeft(8,'0')));
        try
        {
            var value=ch.Measure(int.Parse(Offset.Text),int.Parse(Bit.Text),int.Parse(Size.Text),
                Signed.IsChecked==true,Order.SelectedIndex==1,Number(Scale.Text),Number(Shift.Text));
            Result.Text=$"{ch.Name}   /   Conversão manual     {value:G9} {Unit.Text}";
        }
        catch(Exception ex){Result.Text=ch.Name+"   /   "+ex.Message;}
    }
}