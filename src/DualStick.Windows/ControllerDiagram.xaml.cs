using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DualStick.Core;
using Path = System.Windows.Shapes.Path;

namespace DualStick.Windows;

internal sealed partial class ControllerDiagram : Canvas
{
    internal static readonly (string Id, string Text, int X, int Y, int Width, int Height)[] Parts =
    [
        ("LS","",474,248,92,92), ("X","X",800,207,44,44), ("Y","Y",753,248,44,44),
        ("A","A",847,248,44,44), ("B","B",800,287,44,44),
        ("L","L",474,132,96,27), ("R","R",806,132,96,27), ("ZL","ZL",474,105,96,27), ("ZR","ZR",806,105,96,27),
        ("Plus","",715,202,28,28), ("Minus","",567,202,28,28), ("Capture","",598,249,28,28),
        ("Home","",683,249,28,28), ("RS","",720,332,84,84), ("Up","",548,304,24,30),
        ("Down","",548,359,24,30), ("Left","",519,332,29,24), ("Right","",577,332,29,24)
    ];

    public ControllerDiagram() => InitializeComponent();

    private static Rect SwitchPartBounds(double x, double y, double width, double height) =>
        new(x - 320 - width / 2, y - 60 - height / 2, width, height);

    internal IEnumerable<(string Id, string Text, Rect Bounds)> AssignmentTargets()
    {
        if (Model.Family == PadFamily.SwitchPro)
        {
            foreach (var (id, text, x, y, width, height) in Parts)
                yield return (id, text, SwitchPartBounds(x, y, width, height));
        }
        else
        {
            foreach (var (id, region) in regions)
                yield return (id, "", new Rect(GetLeft(region), GetTop(region), region.Width, region.Height));
        }
    }

    private Canvas? alternate;
    private Dictionary<string,Border> regions=[];
    private System.Windows.Shapes.Ellipse[] alternateAxes=[];
    private static readonly Brush PressedFill=new SolidColorBrush(Color.FromArgb(140,174,235,104));
    internal PadModel Model { get; private set; }=PadModel.Switch;
    internal IReadOnlyDictionary<string,Border> Regions => regions;
    internal void SetModel(PadModel model)
    {
        if (model==Model) return;
        if(alternate!=null) Children.Remove(alternate);
        Model=model;alternate=null;regions.Clear();alternateAxes=[];
        bool original=model.Family==PadFamily.SwitchPro;
        foreach(UIElement child in Children) child.Visibility=original?Visibility.Visible:Visibility.Collapsed;
        if(original) return;
        var artwork=new ResourceDictionary {Source=new Uri("/DualStickInput;component/PadArtwork.xaml",UriKind.Relative)};
        var family=model.Family==PadFamily.DualSenseEdge?PadFamily.DualSense:model.Family;
        alternate=(Canvas)artwork[family.ToString()];
        if(model.Family==PadFamily.DualSenseEdge)
        {
            foreach(var (id,x) in new[]{("FnLeft",203d),("FnRight",392d)})
            {
                var fn=new Border {Tag=id,Width=46,Height=20,CornerRadius=new CornerRadius(8),
                    BorderBrush=Outline,BorderThickness=new Thickness(2),Child=new TextBlock {Text="Fn",Foreground=Outline,
                    FontSize=13,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
                SetLeft(fn,x);SetTop(fn,307);alternate.Children.Add(fn);
            }
        }
        regions=alternate.Children.OfType<Border>().ToDictionary(b=>(string)b.Tag);
        alternateAxes=alternate.Children.OfType<System.Windows.Shapes.Ellipse>().ToArray();
        foreach(var axis in alternateAxes) axis.RenderTransform=new TranslateTransform();
        Children.Add(alternate);
    }

    internal void SetShoulderStroke(string id, Brush brush)
    {
        if(alternate==null) ((Path)FindName("Edge"+id)).Stroke=brush;
    }
    private readonly Dictionary<string,Border> buttonCells=[];
    private static readonly Brush Outline=Brushes.Gainsboro;
    internal void BuildButtonDiagram(bool trackAxes = false)
    {
        LeftStickRing.Stroke=Outline;
        foreach (var (id,text,x,y,width,height) in ControllerDiagram.Parts)
        {
            bool face=id is "A" or "B" or "X" or "Y";
            bool stick=id is "LS" or "RS";
            bool shoulder=id is "L" or "R" or "ZL" or "ZR";
            string glyph=id switch
            {
                "LS" or "RS"=>id, "Up"=>"▴", "Down"=>"▾", "Left"=>"◂", "Right"=>"▸",
                "Plus"=>"+", "Minus"=>"−", "Home"=>"⌂", "Capture"=>"◎", _=>text
            };
            var label=new TextBlock { Text=glyph, FontSize=face || stick ? 24 : 18, FontWeight=FontWeights.SemiBold,
                Foreground=Outline, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
            var cell=new Border { Child=label, Width=stick ? 49 : shoulder ? 46 : width, Height=stick ? 49 : height,
                CornerRadius=new(stick || face || id is "Plus" or "Minus" or "Home" ? 30 : 5),
                BorderBrush=Outline, BorderThickness=new(face ? 2.8 : 0), Tag=id };
            // The outline already includes the system and D-pad symbols at rest.
            label.Visibility=text.Length>0 || stick ? Visibility.Visible : Visibility.Hidden;
            var bounds = SwitchPartBounds(x, y, cell.Width, cell.Height);
            SetLeft(cell, bounds.Left);
            SetTop(cell, bounds.Top);
            AutomationProperties.SetName(cell,id);
            Children.Add(cell);
            buttonCells.Add(id,cell);
            if (stick && trackAxes)
            {
                var ring = id == "LS" ? LeftStickRing : RightStickRing;
                ring.RenderTransform = cell.RenderTransform = new TranslateTransform();
                label.Text = "";
            }
        }
    }
    internal void ShowPressedButtons(IReadOnlySet<string>? pressed)
    {
        if(alternate!=null)
        {
            foreach(var (id,cell) in regions)
            {
                bool down=pressed?.Contains(id)==true;
                if((cell.Background!=null)==down) continue;
                cell.Background=down?PressedFill:null;
                AutomationProperties.SetItemStatus(cell,down?"押下中":"");
            }
            return;
        }
        foreach (var (id,cell) in buttonCells)
        {
            bool down=pressed?.Contains(id)==true;
            if ((cell.Background!=null)==down) continue;
            var label=(TextBlock)cell.Child;
            cell.Background=down ? OrbitDial.Signal : null;
            label.Foreground=down ? Brushes.Black : Outline;
            label.Visibility=!down && id is ("Plus" or "Minus" or "Home" or "Capture" or "Up" or "Down" or "Left" or "Right")
                ? Visibility.Hidden : Visibility.Visible;
            if (id is "L" or "R" or "ZL" or "ZR") SetShoulderStroke(id,down ? OrbitDial.Signal : Outline);
            AutomationProperties.SetItemStatus(cell,down ? "押下中" : "");
        }
    }
    internal void ShowMonitorFrame(InputFrame? frame)
    {
        ShowPressedButtons(frame?.Buttons);
        if(alternate!=null)
        {
            Move(alternateAxes[0],frame?.LeftX??0,frame?.LeftY??0);
            Move(alternateAxes[1],frame?.RightX??0,frame?.RightY??0);
            return;
        }
        Move(LeftStickRing, frame?.LeftX ?? 0, frame?.LeftY ?? 0);
        Move(RightStickRing, frame?.RightX ?? 0, frame?.RightY ?? 0);

        static void Move(System.Windows.Shapes.Ellipse ring, double x, double y)
        {
            var position = (TranslateTransform)ring.RenderTransform;
            position.X = double.IsFinite(x) ? Math.Clamp(x, -1, 1) * 17 : 0;
            position.Y = double.IsFinite(y) ? Math.Clamp(y, -1, 1) * 17 : 0;
            bool displaced = Math.Abs(position.X) + Math.Abs(position.Y) > 1;
            ring.Stroke = displaced ? OrbitDial.Signal : Outline;
            ring.Fill = displaced ? Brushes.DarkSlateGray : null;
        }
    }
}
