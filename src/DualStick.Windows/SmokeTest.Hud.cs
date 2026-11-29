using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

public static partial class SmokeTest
{
    private static async Task CheckFloatingDials(Profile profile,nint target,string directory)
    {
        var hud=new HudWindow();
        try
        {
            hud.ApplySettings(profile.Hud);hud.Show();hud.UpdateLayout();
            profile.Options=profile.Options with {GroupMode=GroupMode.Latched,OnReturnRightOnlyGroup=profile.Left[Direction.North]};
            var engine=profile.CreateEngine();
            var neutral=new InputFrame(0,0,0,0,new HashSet<string>());
            void Step(InputFrame frame,string? label=null,string? cause=null,int age=0)
            {
                var result=engine.Step(frame);
                hud.Update(new(new(frame,"Pro Controller","",0),new(result,"入力中",null,0),"入力中","",true,"",
                    RecentActionLabel:label,RecentActionCause:cause,RecentActionAtMs:SdlInput.Now-age),profile);
                hud.UpdateLayout();
            }
            var dials=hud.FloatingDials;
            bool ShowsGroup(string id)
            {
                var group=profile.Groups.Single(g=>g.Id==id);
                return Enum.GetValues<Direction>().Zip(dials.FrontDial.Children.OfType<Border>()).All(pair=>
                {
                    var action=pair.First==Direction.Center ? group.CenterAction : group.Slots.GetValueOrDefault(pair.First);
                    return (pair.Second.ToolTip as string)==(action==null ? null : profile.Label(action).Replace(" (半角)","").Replace(" (全角)",""));
                });
            }
            Step(neutral);
            var anchor=dials.BackDial.PointToScreen(new Point());
            var size=hud.RenderSize;
            Require(dials.BackDial.IsVisible && !dials.Front.IsVisible && !hud.OrbitPanel.IsVisible,"Idle floating HUD chrome");
            Capture(hud,Path.Combine(directory,"floating-hud-idle.png"));
            Step(neutral,profile.Label("key:Enter"),"direct-button");
            Require(dials.ActionPlate.IsVisible && dials.DirectAction.Text=="Enter","Missing single-button Enter");
            Step(neutral,profile.Label("key:Backspace"),"hold-button");
            Require(dials.DirectAction.Text=="BS" && dials.BackDial.PointToScreen(new Point())==anchor,"Backspace label or left dial moved");
            foreach (var (fullLabel,expected) in new[]{
                (profile.Label("key:Backspace")+"（長押し）","BS長押"),(profile.Label("key:Shift")+"（保持）","Shift中"),
                (profile.Label("key:PageDown"),"PgDn"),(profile.Label("layer:toggle"),"英⇄かな"),
                (profile.Label("transform:combined"),"小゛゜"),(profile.Label("transform:combined")+" → ぱ","小濁→ぱ")})
            {
                Step(neutral,fullLabel,"direct-button");
                Require(dials.DirectAction.Text==expected && Equals(dials.ActionPlate.ToolTip,fullLabel),"HUD alias or full tooltip: "+fullLabel);
            }
            Capture(hud,Path.Combine(directory,"floating-hud-direct.png"));
            var measure=new TextBlock {FontFamily=dials.DirectAction.FontFamily,FontWeight=dials.DirectAction.FontWeight,FontSize=dials.DirectAction.FontSize};
            foreach (string label in Profile.Japanese().Actions.Values.Select(a=>a.Label).Append("キー Backspace（長押し）")
                .Append("キー Shift（保持）").Append("直前文字の小文字・濁点・半濁点 → ぱ").Distinct())
            {
                measure.Text=HudLabels.Short(label);
                measure.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                Require(measure.DesiredSize.Width<=dials.DirectAction.ActualWidth,"HUD abbreviation does not fit at full size: "+label);
            }
            string custom=new string('長',40);
            Step(neutral,custom,"direct-button");
            Require(dials.DirectAction.FontSize==16 && dials.DirectAction.TextTrimming==TextTrimming.CharacterEllipsis
                && Equals(dials.ActionPlate.ToolTip,custom) && dials.BackDial.PointToScreen(new Point())==anchor,"Custom action feedback shrank or moved");
            Step(neutral,"Backspace","hold-button",700);
            Require(!dials.ActionPlate.IsVisible,"Expired single-button feedback");
            Step(neutral,"し","right-return");
            Require(!dials.ActionPlate.IsVisible,"Stick output displayed as a direct button");
            var gesture=neutral with {LeftX=1,LeftY=-1,RightX=-1};
            Step(gesture with {RightX=0});
            var centerCell=Enum.GetValues<Direction>().Zip(dials.FrontDial.Children.OfType<Border>()).Single(p=>p.First==Direction.Center).Second;
            var centerPosition=centerCell.PointToScreen(new Point());
            var initialScale=centerCell.TransformToAncestor(hud).Transform(new Point(10,0))-centerCell.TransformToAncestor(hud).Transform(new Point());
            await Task.Delay(340);
            Require(centerPosition==centerCell.PointToScreen(new Point()) && Math.Abs(initialScale.X-10)<.01
                && dials.FrontDial.Expansion==1,"Group center moved or scaled during expansion");
            var centerBrush=centerCell.Background;
            Require(centerCell.IsVisible && centerCell.BorderBrush!=null && centerBrush!=null && ((TextBlock)centerCell.Child).Text=="さ",
                "Group center not rendered on foreground dial");
            Step(gesture);
            Require(centerCell.Background==centerBrush && centerCell.PointToScreen(new Point())==centerPosition,
                "Center emphasis or position changed during candidate selection");
            var offset=OrbitDial.SlotOffset(Direction.NorthEast);
            Require(dials.Front.IsVisible && ShowsGroup(profile.Left[Direction.NorthEast])
                && dials.FrontDial.ActiveDirection==Direction.West && Math.Abs(dials.Offset.X-offset.X)<.01
                && Math.Abs(dials.Offset.Y-offset.Y)<.01 && Math.Abs(dials.Zoom.ScaleX-1)<.01
                && dials.BackDial.Opacity<dials.Front.Opacity,"Floating candidate dial or origin mismatch");
            var selectedImage=Path.Combine(directory,"floating-hud-selected.png");
            Capture(hud,selectedImage);
            using (var selectedStream=File.OpenRead(selectedImage))
            {
                var selectedBitmap=new FormatConvertedBitmap(BitmapFrame.Create(selectedStream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad),PixelFormats.Bgra32,null,0);
                var origin=dials.FrontDial.TranslatePoint(new Point(86,86),hud);
                int Alpha(int dx,int dy)
                {
                    var rgba=new byte[4];
                    selectedBitmap.CopyPixels(new Int32Rect((int)origin.X+dx,(int)origin.Y+dy,1,1),rgba,4,0);
                    return rgba[3];
                }
                int solid=(int)Math.Round(255*hud.Opacity);
                Require(Alpha(-28,-10)>solid*.65 && Alpha(-28,-10)<solid*.9 && Math.Abs(Alpha(28,-10)-solid)<=1
                    && Math.Abs(Alpha(0,0)-solid)<=1 && Math.Abs(Alpha(-12,75)-solid)<=1,
                    "Reveal must affect only the overlapping face near the center, preserving the label and rim");
            }
            Step(neutral);Step(neutral with {Buttons=new HashSet<string>{"L"}});
            await Task.Delay(210);
            Require(dials.Front.IsVisible && ShowsGroup(profile.Layers.Single(b=>b.Button=="L").GroupId)
                && Math.Abs(dials.Offset.X)<.01 && Math.Abs(dials.Offset.Y)<.01,
                "Quick reopen lost button group");
            var buttonImage=Path.Combine(directory,"floating-hud-button-group.png");
            Capture(hud,buttonImage);
            using var image=File.OpenRead(buttonImage);
            var disc=new FormatConvertedBitmap(BitmapFrame.Create(image,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad),
                PixelFormats.Bgra32,null,0);
            var center=dials.Front.TranslatePoint(new Point(dials.Front.ActualWidth/2,dials.Front.ActualHeight/2),hud);
            var pixel=new byte[4];
            // Sample the face between the spokes, rings and labels.
            foreach (var offsetPoint in new[]{new Point(28,10),new Point(24,-73)})
            {
                disc.CopyPixels(new Int32Rect((int)(center.X+offsetPoint.X),(int)(center.Y+offsetPoint.Y),1,1),pixel,4,0);
                // The saved HUD opacity is applied when WPF composites the window.
                Require(Math.Abs(pixel[0]-0x2F)<=1 && Math.Abs(pixel[1]-0x31)<=1 && Math.Abs(pixel[2]-0x22)<=1
                    && Math.Abs(pixel[3]-Math.Round(255*hud.Opacity))<=1,"Floating dial lost the flat Orbit face or HUD opacity");
            }
            Step(neutral);await Task.Delay(220);
            Require(!dials.Front.IsVisible && dials.BackDial.Opacity==1,"Latched group kept the dial open at rest");
            Step(neutral with {Connected=false});Step(neutral);Step(neutral with {RightX=-1});
            Require(dials.Front.IsVisible && ShowsGroup(profile.Left[Direction.North]),
                "Standalone right stick did not show its candidates");
            Step(neutral with {Connected=false});
            Require(!dials.Front.IsVisible && anchor==dials.BackDial.PointToScreen(new Point()) && size==hud.RenderSize
                && Native.GetForegroundWindow()==target,"Floating HUD moved, retained stale input or stole focus");
        }
        finally {hud.Close();}
    }
    private static void CheckOrbit(HudWindow hud,Profile profile,string directory)
    {
        var engine=profile.CreateEngine();
        var neutral=new InputFrame(0,0,0,0,new HashSet<string>());
        engine.Step(neutral);
        var frame=neutral with {LeftY=-1,RightX=-1};
        var result=engine.Step(frame);
        var state=new HostSnapshot(new(frame,"Pro Controller","",0),new(result,"入力中",null,0),"入力中","",true,"");
        var idle=state with {Sample=state.Sample! with {Frame=neutral},
            Result=new(profile.CreateEngine().Step(neutral),"入力中",null,0)};
        foreach (bool detailsOpen in new[]{false,true})
        {
            hud.DetailsToggle.IsChecked=detailsOpen;
            Point[] LayoutPoints()
            {
                hud.UpdateLayout();
                var points=new List<Point>
                {
                    hud.PointToScreen(new Point(hud.ActualWidth,hud.ActualHeight)),
                    hud.GroupDial.PointToScreen(new Point()), hud.CandidateDial.PointToScreen(new Point()),
                    hud.ConnectionDot.PointToScreen(new Point()), hud.LayerLabel.PointToScreen(new Point()),
                    hud.DetailsToggle.PointToScreen(new Point()), hud.StateLabel.PointToScreen(new Point()),
                    hud.ButtonFeedback.PointToScreen(new Point())
                };
                if (detailsOpen) points.Add(hud.ButtonDiagram.PointToScreen(new Point()));
                return points.ToArray();
            }
            hud.Update(idle,profile);
            var before=LayoutPoints();
            foreach (var snapshot in new[]{state, idle with {RecentActionLabel=new string('あ',80),RecentActionAtMs=SdlInput.Now,
                         VisibleButtons=Profile.PhysicalButtons.ToHashSet()},idle})
            {
                hud.Update(snapshot,profile);
                Require(before.SequenceEqual(LayoutPoints()),"Input feedback shifted the HUD or its controls");
                Require(hud.Reading.IsVisible==(snapshot!=idle),"Idle/active HUD feedback visibility");
            }
        }
        hud.DetailsToggle.IsChecked=false;
        hud.Update(state,profile);
        Require(hud.GroupDial.ActiveDirection==Direction.North && hud.CandidateDial.ActiveDirection==Direction.West
            && hud.Reading.IsVisible && hud.Reading.Text=="か行　←　き" && hud.LayerLabel.Text=="かな" && hud.ConnectionLabel.Text=="USB 接続中","Orbit kana candidate");
        Capture(hud,Path.Combine(directory,"hud-orbit.png"));
        var symbols=profile.Copy();
        var groupIndex=symbols.Groups.FindIndex(g=>g.Id==result.GroupId);
        var source=symbols.Groups[groupIndex];
        foreach (var (id,expected) in new[]{("symbol:!","!"),("symbol:！","！"),("symbol:space","スペース"),("symbol:fullwidth-space","スペース")})
        {
            symbols.Groups[groupIndex]=source with {CenterAction=id, Slots=new Dictionary<Direction,string>(source.Slots){[Direction.West]=id}};
            var symbolEngine=symbols.CreateEngine();
            symbolEngine.Step(neutral);
            var symbolResult=symbolEngine.Step(frame);
            hud.Update(state with {Result=new(symbolResult,"入力中",null,0)},symbols);
            var matches=hud.CandidateDial.Children.OfType<Border>().Count(cell=>
                cell.Child is TextBlock label && label.Text==expected && Equals(cell.ToolTip,expected));
            Require(matches>=2 && hud.Reading.Text=="か行　←　"+expected,"HUD candidate width annotation: "+id);
            hud.Update(idle with {RecentActionLabel=symbols.Label(id),RecentActionAtMs=SdlInput.Now},symbols);
            Require(hud.Reading.Text=="入力："+expected,"HUD recent action width annotation: "+id);
        }
        engine=profile.CreateEngine(InputLayer.Latin);
        engine.Step(neutral);
        var buttonFrame=neutral with {Buttons=new HashSet<string>{"L"}};
        var buttonState=state with {Sample=state.Sample! with {Frame=buttonFrame},Result=new(engine.Step(buttonFrame),"入力中",null,0,InputLayer:InputLayer.Latin),
            VisibleButtons=buttonFrame.Buttons,LastOutput="テスト送出結果"};
        hud.DetailsToggle.IsChecked=true; hud.Update(buttonState,profile); hud.UpdateLayout();
        var indicators=hud.ButtonDiagram.Children.OfType<Border>().ToDictionary(cell=>(string)cell.Tag);
        Require(hud.ButtonDiagram.IsVisible && indicators.Keys.ToHashSet().SetEquals(Profile.PhysicalButtons)
            && hud.ButtonFeedback.Text=="L" && indicators["L"].Background==OrbitDial.Signal
            && hud.GroupDial.ActiveDirection==null && hud.LayerLabel.Text=="英字" && hud.Reading.Text.StartsWith("L · "),"Orbit button group/details");
        hud.Update(buttonState with {RecentActionAtMs=SdlInput.Now,RecentActionCause="group-button-return",RecentActionLabel="a"},profile);
        Require(hud.CandidateDial.ActiveDirection==Direction.Center && hud.Reading.Text=="入力：a","Orbit center feedback");
        foreach (var held in Profile.PhysicalButtons.Select(id=>new[]{id}).Append(["L","ZR","Down","A"]))
        {
            var pressed=held.ToHashSet();
            var sample=neutral with {Buttons=pressed};
            hud.Update(buttonState with {Sample=state.Sample! with {Frame=sample},VisibleButtons=pressed,
                Result=new(engine.Step(sample),"入力中",null,0,InputLayer:InputLayer.Latin)},profile);
            Require(pressed.SetEquals(indicators.Where(pair=>pair.Value.Background==OrbitDial.Signal).Select(pair=>pair.Key)),
                "Incorrect pressed buttons on the controller diagram");
        }
        Capture(hud,Path.Combine(directory,"hud-controller-details.png"));
        hud.Update(state with {Sample=state.Sample! with {Frame=neutral},Result=new(profile.CreateEngine().Step(neutral),"入力中",null,0),
            VisibleButtons=Profile.PhysicalButtons.ToHashSet()},profile);
        Require(!hud.Reading.IsVisible && indicators.Values.All(cell=>cell.Background==null),"Idle HUD retained a reading or released button");
        hud.DetailsToggle.IsChecked=false;
        hud.Update(state with {Sample=new(neutral with {Connected=false},"","",0),Result=null,Running=false,State="切断"},profile);
        Require(hud.GroupDial.ActiveDirection==null && hud.CandidateDial.ActiveDirection==null && hud.ConnectionLabel.Text=="USB 未接続"
            && !hud.Reading.IsVisible && !hud.ButtonDiagram.IsVisible && hud.ButtonFeedback.Text=="" && hud.StateLabel.Text=="切断","Orbit disconnect left stale feedback");
    }
}
