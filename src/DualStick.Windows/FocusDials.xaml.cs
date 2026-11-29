using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

internal sealed partial class FocusDials : UserControl
{
    private (InputLayer Layer, string Id, Direction? Direction, string? Button)? selection;

    public FocusDials()
    {
        InitializeComponent();
        IsVisibleChanged+=(_,_)=> { if (!IsVisible) Close(immediate:true); };
    }

    internal void Update(InputLayer layer, EngineResult? result, bool engaged, bool ready, string directAction,
        Func<Direction,string> groupLabel, Func<Direction,string> slotLabel, Direction? active)
    {
        BackDial.Update(groupLabel,engaged ? result?.GroupDirection : null,abbreviateKanaRows:true,hideSelected:true);
        DirectAction.Text=HudLabels.Short(directAction);
        ActionPlate.ToolTip=directAction.Length==0 ? null : HudLabels.Full(directAction);
        ActionPlate.Visibility=directAction.Length==0 ? Visibility.Hidden : Visibility.Visible;
        if (!engaged || result?.GroupId is not {} id)
        {
            Close(immediate:!ready || selection is {} previous && previous.Layer!=layer);
            return;
        }

        FrontDial.Update(slotLabel,active);
        var next=(layer,id,result.GroupDirection,result.GroupButton);
        if (selection==next) return;
        selection=next;
        bool buttonGroup=result.GroupButton!=null;
        var offset=OrbitDial.SlotOffset(buttonGroup ? Direction.Center : result.GroupDirection ?? Direction.NorthEast);
        bool opening=Front.Visibility!=Visibility.Visible;
        Front.Visibility=Visibility.Visible;
        if (!buttonGroup && result.GroupDirection!=null)
        {
            bool resume=!opening && FrontDial.RevealOffset==offset;
            FrontDial.SetRevealOrigin(offset);
            Animate(Offset,TranslateTransform.XProperty,offset.X,0);
            Animate(Offset,TranslateTransform.YProperty,offset.Y,0);
            Animate(Zoom,ScaleTransform.ScaleXProperty,1,0);
            Animate(Zoom,ScaleTransform.ScaleYProperty,1,0);
            Animate(Front,OpacityProperty,1,0);
            if (!resume) Animate(FrontDial,OrbitDial.ExpansionProperty,0,0);
            Animate(FrontDial,OrbitDial.ExpansionProperty,1,280,linear:true);
            Animate(BackDial,OpacityProperty,.45,235,delay:45);
            return;
        }
        FrontDial.SetRevealOrigin(null);
        Animate(FrontDial,OrbitDial.ExpansionProperty,1,0);
        if (opening)
        {
            Animate(Zoom,ScaleTransform.ScaleXProperty,.24,0);
            Animate(Zoom,ScaleTransform.ScaleYProperty,.24,0);
        }
        Animate(Offset,TranslateTransform.XProperty,offset.X,opening ? 0 : 150);
        Animate(Offset,TranslateTransform.YProperty,offset.Y,opening ? 0 : 150);
        Animate(BackDial,OpacityProperty,buttonGroup ? 0 : .45,165);
        Animate(Zoom,ScaleTransform.ScaleXProperty,1,190);
        Animate(Zoom,ScaleTransform.ScaleYProperty,1,190);
        Animate(Front,OpacityProperty,1,135);
    }

    private void Close(bool immediate)
    {
        if (Front.Visibility!=Visibility.Visible || (selection==null && !immediate)) return;
        selection=null;
        int ms=immediate ? 0 : 125;
        Animate(BackDial,OpacityProperty,1,ms);
        if (FrontDial.RevealOffset!=null)
            Animate(FrontDial,OrbitDial.ExpansionProperty,0,ms,linear:true);
        else
        {
            Animate(Zoom,ScaleTransform.ScaleXProperty,.24,ms);
            Animate(Zoom,ScaleTransform.ScaleYProperty,.24,ms);
        }
        Animate(Front,OpacityProperty,0,ms,()=> { if (selection==null) Front.Visibility=Visibility.Collapsed; });
    }

    private static void Animate(DependencyObject target, DependencyProperty property, double value, int ms, Action? finished=null,bool linear=false,int delay=0)
    {
        var from=(double)target.GetValue(property);
        var animatable=(IAnimatable)target;
        animatable.BeginAnimation(property,null);
        if (ms==0 || from==value || !SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast)
        {
            target.SetValue(property,value);
            finished?.Invoke();
            return;
        }
        target.SetValue(property,delay==0 ? value : from);
        var motion=new DoubleAnimation(from,value,TimeSpan.FromMilliseconds(ms))
        {
            BeginTime=TimeSpan.FromMilliseconds(delay),FillBehavior=FillBehavior.Stop,
            EasingFunction=linear ? null : new CubicEase {EasingMode=EasingMode.EaseOut}
        };
        if (delay!=0) motion.Completed+=(_,_)=>target.SetValue(property,value);
        if (finished!=null) motion.Completed+=(_,_)=>finished();
        animatable.BeginAnimation(property,motion);
    }
}
