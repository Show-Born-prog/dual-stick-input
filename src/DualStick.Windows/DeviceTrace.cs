using System.Text;
using System.Windows;
using System.Windows.Controls;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

internal static class DeviceTrace
{
    public static int RunLive(string directory)
    {
        Directory.CreateDirectory(directory);
        var logPath=Path.Combine(directory,"live-device-comparison.log");
        var log=new List<string>();
        var exit=1;
        ControllerHost? host=null;
        Window? window=null;
        try
        {
            var profilePath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DualStick","profile.json");
            host=new ControllerHost(profilePath);
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            var instruction=new TextBlock
            {
                Text="実入力先をクリックしてから、Homeを押して離し、Lだけを短く押して離してください。",
                FontSize=20,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(18)
            };
            var state=new TextBlock { FontSize=15,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(18,0,18,18) };
            window=new Window
            {
                Title="DualStick 実出力経路診断",Width=760,Height=280,Topmost=true,
                Content=new StackPanel
                {
                    Children=
                    {
                        instruction,
                        new TextBlock
                        {
                            Text="保存済みProfile、実USB、実フォーカス監視、Windows SendInputを使用します。成功時は入力先へ a が1回送られます。入力文章は記録しません。",
                            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(18,0,18,12)
                        },
                        state
                    }
                }
            };
            window.Show();

            app.Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    var loaded=host.GetProfile();
                    var latinButton=loaded.LatinLayers.SingleOrDefault(binding=>binding.Button=="L");
                    var latinGroup=latinButton is null ? null : loaded.LatinGroups.SingleOrDefault(group=>group.Id==latinButton.GroupId);
                    log.Add($"PROFILE path={host.ProfilePath} version={loaded.Version} mode={loaded.Options.CommitMode} pause={loaded.PauseButton} " +
                        $"kanaHome={loaded.Buttons.GetValueOrDefault("Home") ?? "<none>"} latinHome={loaded.LatinButtons.GetValueOrDefault("Home") ?? "<none>"} " +
                        $"latinGroupButton=L->{latinButton?.GroupId ?? "<none>"} center={latinGroup?.CenterAction ?? "<none>"} groupButtonCenter={loaded.LatinControls.OnReturnGroupButtonCenter}");
                    using var focus=new FocusMonitor();
                    using var input=new SdlInput();
                    host.RequestStart();
                    var deadline=DateTime.UtcNow.AddSeconds(60);
                    HashSet<string>? previousButtons=null;
                    InputLayer? previousLayer=null;
                    InputStatus? previousStatus=null;
                    FocusToken? previousFocus=null;
                    var targetReady=false;
                    var latinReady=false;
                    var sawLDown=false;
                    while(DateTime.UtcNow<deadline)
                    {
                        var sample=input.Read();
                        var now=SdlInput.Now;
                        var focusReads=new List<FocusToken>();
                        FocusToken ReadFocus()
                        {
                            var value=focus.Read();focusReads.Add(value);return value;
                        }
                        var snapshot=host.ProcessSample(sample,ReadFocus,now);
                        var result=snapshot.Result;
                        var buttons=sample.Frame.Buttons.ToHashSet(StringComparer.Ordinal);
                        var currentFocus=focusReads.FirstOrDefault();
                        var changed=previousButtons is null || !buttons.SetEquals(previousButtons)
                            || result?.InputLayer!=previousLayer || result?.Engine.Status!=previousStatus
                            || currentFocus!=previousFocus || result?.Engine.Emissions.Count>0 || result?.Output is not null;
                        if(changed)
                        {
                            log.Add(Format("sample","LIVE_USB",sample.Frame,sample.TimestampMs,now,currentFocus,snapshot,-1)
                                +$" focusReads=[{string.Join(';',focusReads.Select(value=>$"({value.Window},{value.Control},{value.Revision})"))}]");
                        }
                        state.Text=$"SDL: {(sample.Frame.Connected?"接続":"未接続")} / ボタン: {(buttons.Count==0?"なし":string.Join(",",buttons))} / " +
                            $"レイヤー: {result?.InputLayer} / 状態: {result?.Engine.Status} / 出力: {result?.Output?.Message ?? "なし"}";
                        if(!targetReady && snapshot.Running && result?.Engine.Status==InputStatus.Ready && buttons.Count==0)
                        {
                            targetReady=true;
                            instruction.Text="入力先を認識しました。Homeを押して離し、英字への切替完了を待ってください。";
                            log.Add("LIVE_STAGE target-ready");
                        }
                        if(targetReady && !latinReady && result?.InputLayer==InputLayer.Latin
                            && result.Engine.Status==InputStatus.Ready && buttons.Count==0)
                        {
                            latinReady=true;
                            instruction.Text="英字レイヤーを確認しました。スティックと他ボタンに触れず、Lだけを短く押して離してください。";
                            log.Add("LIVE_STAGE latin-ready");
                        }
                        if(latinReady && buttons.Contains("L")) sawLDown=true;
                        var lReleased=sawLDown && previousButtons?.Contains("L")==true && !buttons.Contains("L");
                        previousButtons=buttons;previousLayer=result?.InputLayer;previousStatus=result?.Engine.Status;previousFocus=currentFocus;
                        if(lReleased)
                        {
                            var success=result?.PerformedCause=="group-button-return" && result.Output is {Success:true};
                            exit=success ? 0 : 2;
                            log.Add($"LIVE_RESULT success={success} layer={result?.InputLayer} engineEmissions={result?.Engine.Emissions.Count ?? 0} " +
                                $"performed={result?.PerformedActionId ?? "<none>"}:{result?.PerformedCause ?? "<none>"} " +
                                $"output={(result?.Output is null ? "<none>" : $"success={result.Output.Success},failure={result.Output.Failure},requested={result.Output.Requested},inserted={result.Output.Inserted}")}");
                            instruction.Text=success ? "診断経路は成功しました。入力先を確認してください。" : "不発を記録しました。原因をログから確認します。";
                            await Task.Delay(1200);break;
                        }
                        await Task.Delay(4);
                    }
                    if(!log.Any(line=>line.StartsWith("LIVE_RESULT",StringComparison.Ordinal)))
                        log.Add("LIVE_RESULT success=false timeout=true");
                }
                catch(Exception ex)
                {
                    log.Add("FAIL "+ex);instruction.Text="診断を完了できませんでした。ログを確認します。";await Task.Delay(1000);
                }
                finally
                {
                    host.Stop();File.WriteAllLines(logPath,log,Encoding.UTF8);window.Close();app.Shutdown();
                }
            });
            app.Run();
        }
        catch(Exception ex)
        {
            log.Add("FAIL "+ex);host?.Stop();File.WriteAllLines(logPath,log,Encoding.UTF8);window?.Close();
        }
        return exit;
    }

    public static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var logPath=Path.Combine(directory,"device-comparison.log");
        var log=new List<string>();
        var exit=1;
        ControllerHost? actualHost=null;
        Window? window=null;
        try
        {
            var profilePath=Path.Combine(directory,"device-comparison-profile.json");
            var profile=Profile.Japanese();
            profile.Options=profile.Options with { CommitMode=CommitMode.OnReturn };
            profile.LatinControls.OnReturnGroupButtonCenter=true;
            profile.LatinLayers=[new("L",profile.LatinLeft[Direction.NorthWest])];
            profile.Buttons["Home"]="layer:toggle";
            profile.LatinButtons["Home"]="layer:toggle";
            ProfileStore.Save(profilePath,profile);

            var actualKeyboard=new RecordingKeyboard();
            actualHost=new ControllerHost(profilePath,actualKeyboard,new(500,50));
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            var instruction=new TextBlock
            {
                Text="準備中です。コントローラーから手を離してください。",
                FontSize=20,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(18)
            };
            var state=new TextBlock { FontSize=15,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(18,0,18,18) };
            window=new Window
            {
                Title="DualStick USB入力比較診断",Width=720,Height=260,Topmost=true,
                Content=new StackPanel
                {
                    Children=
                    {
                        instruction,
                        new TextBlock
                        {
                            Text="OSへキーは送りません。軸・ボタン・状態・ActionId・出力要求だけを記録します。",
                            Margin=new Thickness(18,0,18,12)
                        },
                        state
                    }
                }
            };
            window.Show();

            app.Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    var focus=new FocusToken(1,1,0);
                    var loaded=actualHost.GetProfile();
                    var latinButton=loaded.LatinLayers.Single(binding=>binding.Button=="L");
                    var latinGroup=loaded.LatinGroups.Single(group=>group.Id==latinButton.GroupId);
                    log.Add($"PROFILE version={loaded.Version} mode={loaded.Options.CommitMode} pause={loaded.PauseButton} " +
                        $"kanaHome={loaded.Buttons.GetValueOrDefault("Home") ?? "<none>"} latinHome={loaded.LatinButtons.GetValueOrDefault("Home") ?? "<none>"} " +
                        $"latinGroupButton=L->{latinButton.GroupId} center={latinGroup.CenterAction ?? "<none>"} groupButtonCenter={loaded.LatinControls.OnReturnGroupButtonCenter}");

                    var neutral=new InputFrame(0,0,0,0,new HashSet<string>());
                    var syntheticKeyboard=new RecordingKeyboard();
                    var syntheticHost=new ControllerHost(profilePath,syntheticKeyboard,new(500,50));
                    HostSnapshot SyntheticStep(string stage,InputFrame frame)
                    {
                        var now=SdlInput.Now;
                        var snapshot=syntheticHost.ProcessSample(new(frame,"Synthetic comparison","Synthetic",now),()=>focus,now);
                        log.Add(Format(stage,"SYNTHETIC",frame,now,now,focus,snapshot,syntheticKeyboard.EventCount));
                        return snapshot;
                    }
                    syntheticHost.RequestStart();SyntheticStep("neutral",neutral);
                    SyntheticStep("Home-down",neutral with {Buttons=new HashSet<string>{"Home"}});
                    SyntheticStep("Home-up",neutral);
                    SyntheticStep("L-down",neutral with {Buttons=new HashSet<string>{"L"}});
                    var syntheticResult=SyntheticStep("L-up",neutral);
                    Require(syntheticResult.Result?.PerformedActionId=="latin:lower:a"
                        && syntheticResult.Result.Output is {Success:true} && syntheticKeyboard.EventCount==2,
                        "合成入力の基準経路が成功しませんでした。");
                    syntheticHost.Stop();log.Add("SYNTHETIC_RESULT success=true");

                    instruction.Text="実USB比較：全操作を離す → Homeを1回押して離す → Lを短く押して離してください。制限時間は45秒です。";
                    state.Text="USB入力を待っています。";
                    using var input=new SdlInput();
                    actualHost.RequestStart();
                    var deadline=DateTime.UtcNow.AddSeconds(45);
                    HashSet<string>? previousButtons=null;
                    InputLayer? previousLayer=null;
                    InputStatus? previousStatus=null;
                    var first=true;
                    while(DateTime.UtcNow<deadline)
                    {
                        var sample=input.Read();
                        var now=SdlInput.Now;
                        var snapshot=actualHost.ProcessSample(sample,()=>focus,now);
                        var result=snapshot.Result;
                        var buttons=sample.Frame.Buttons.ToHashSet(StringComparer.Ordinal);
                        var changed=first || previousButtons is null || !buttons.SetEquals(previousButtons)
                            || result?.InputLayer!=previousLayer || result?.Engine.Status!=previousStatus
                            || result?.Engine.Emissions.Count>0 || result?.Output is not null;
                        if(changed)
                            log.Add(Format("sample","USB",sample.Frame,sample.TimestampMs,now,focus,snapshot,actualKeyboard.EventCount));
                        first=false;previousButtons=buttons;previousLayer=result?.InputLayer;previousStatus=result?.Engine.Status;
                        state.Text=$"SDL: {(sample.Frame.Connected?"接続":"未接続")} / ボタン: {(buttons.Count==0?"なし":string.Join(",",buttons))} / " +
                            $"レイヤー: {result?.InputLayer} / 状態: {result?.Engine.Status}";
                        if(result?.PerformedActionId=="latin:lower:a" && result.Output is {Success:true} && actualKeyboard.EventCount==2)
                        {
                            exit=0;log.Add("USB_RESULT success=true");
                            instruction.Text="診断に成功しました。ウィンドウを閉じます。";
                            await Task.Delay(600);break;
                        }
                        await Task.Delay(4);
                    }
                    if(exit!=0) log.Add("USB_RESULT success=false timeout=true");
                }
                catch(Exception ex)
                {
                    log.Add("FAIL "+ex);
                    instruction.Text="診断を完了できませんでした。ログを確認します。";
                    await Task.Delay(800);
                }
                finally
                {
                    actualHost.Stop();
                    File.WriteAllLines(logPath,log,Encoding.UTF8);
                    window.Close();app.Shutdown();
                }
            });
            app.Run();
        }
        catch(Exception ex)
        {
            log.Add("FAIL "+ex);
            actualHost?.Stop();
            File.WriteAllLines(logPath,log,Encoding.UTF8);
            window?.Close();
        }
        return exit;
    }

    private static string Format(string stage,string source,InputFrame frame,long timestamp,long now,FocusToken focus,
        HostSnapshot snapshot,int outputEventCount)
    {
        var result=snapshot.Result;
        var engine=result?.Engine;
        var output=result?.Output;
        return $"{source} stage={stage} frame=({frame.LeftX:F4},{frame.LeftY:F4},{frame.RightX:F4},{frame.RightY:F4}) " +
            $"buttons=[{string.Join(',',frame.Buttons.Order(StringComparer.Ordinal))}] connected={frame.Connected} enabled={frame.Enabled} " +
            $"timestamp={timestamp} now={now} focus=({focus.Window},{focus.Control},{focus.Revision}) " +
            $"layer={result?.InputLayer} engineStatus={engine?.Status} group={engine?.GroupId ?? "<none>"} right={engine?.RightDirection} " +
            $"candidate={engine?.Candidate ?? "<none>"} emissions=[{string.Join(',',engine?.Emissions.Select(emission=>$"{emission.ActionId}:{emission.Cause}") ?? [])}] " +
            $"held=[{string.Join(',',engine?.HeldActions ?? new HashSet<string>())}] sessionState={result?.State ?? snapshot.State} " +
            $"performed={result?.PerformedActionId ?? "<none>"}:{result?.PerformedCause ?? "<none>"} sent={result?.SentActions} " +
            $"output={(output is null?"<none>":$"success={output.Success},failure={output.Failure},requested={output.Requested},inserted={output.Inserted}")} outputEvents={outputEventCount}";
    }

    private static void Require(bool condition,string message)
    {
        if(!condition) throw new InvalidOperationException(message);
    }

    private sealed class RecordingKeyboard : IKeyboardBackend
    {
        public int EventCount { get; private set; }
        public bool IsPhysicallyDown(ushort key) => false;
        public SendAttempt Send(IReadOnlyList<KeyEvent> events)
        {
            EventCount+=events.Count;
            return new(events.Count,0);
        }
    }
}
