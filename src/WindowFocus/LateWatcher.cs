using System.Windows.Threading;

namespace WindowFocus;

internal sealed class LateWatcher : IDisposable
{
    private readonly Profiles profiles;
    private readonly WorkspaceService workspace;
    private readonly StaWorker worker;
    private readonly Action<string> notify;
    private readonly DispatcherTimer timer;
    private readonly Native.WinEvent callback;
    private readonly HashSet<LateSuggestion> notified=new();
    private readonly LateBatch batch=new();
    private (Guid Id,long Revision,Guid Session,LatePolicy Policy)? configuration;
    private nint showHook,foregroundHook;
    private bool running,dirty,disposed;
    public LateWatcher(Profiles profiles,WorkspaceService workspace,StaWorker worker,Action<string> notify)
    {
        this.profiles=profiles;this.workspace=workspace;this.worker=worker;this.notify=notify;
        timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(800)};
        timer.Tick+=Tick;
        callback=OnEvent;
    }
    public int HookCount=>(showHook!=0?1:0)+(foregroundHook!=0?1:0);
    public void Sync(bool schedule=true)
    {
        if(disposed)return;
        var next=profiles.LateConfiguration;
        if(next!=configuration)
        {
            Detach();
            configuration=next;
            notified.Clear();batch.Reset();
            if(next is not null)
            {
                showHook=Native.SetWinEventHook(0x8002,0x8002,0,callback,0,0,2);
                foregroundHook=Native.SetWinEventHook(3,3,0,callback,0,0,2);
                if(HookCount!=2)
                {
                    Detach();configuration=null;
                    notify("Late-window events are unavailable; use Refresh or Apply explicitly.");
                    return;
                }
            }
        }
        if(schedule&&configuration is not null)Queue();
    }
    private void OnEvent(nint hook,uint evt,nint window,int obj,int child,uint thread,uint time)
    {
        if(disposed||configuration is null||window==0||obj!=0||child!=0)return;
        if(Native.GetWindowThreadProcessId(window,out uint pid)==0||pid==(uint)Environment.ProcessId)return;
        Queue();
    }
    private void Queue()
    {
        dirty=true;
        if(!running&&!timer.IsEnabled)timer.Start();
    }
    private async void Tick(object? sender,EventArgs args)
    {
        timer.Stop();
        if(disposed||running||!dirty)return;
        running=true;dirty=false;
        try
        {
            var message=await worker.RunAsync(()=>{
                Sync(false);
                var policy=configuration?.Policy;
                if(disposed||policy is null)return "";
                var suggestions=workspace.LateSuggestions();
                if(policy==LatePolicy.Confirm)
                {
                    notified.IntersectWith(suggestions);
                    int count=suggestions.Count(notified.Add);
                    return count==0?"":$"{count} window(s) await layout approval in Workspace Inbox.";
                }
                int applied=0,failed=0;
                var eligible=batch.Eligible(suggestions);
                foreach(var suggestion in eligible.Take(4))
                {
                    if(profiles.LateConfiguration!=configuration)break;
                    try
                    {
                        var report=workspace.ApplyLate(suggestion,false);
                        if(report.Complete)applied++;else failed++;
                    }
                    catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception or System.IO.IOException or UnauthorizedAccessException or ArgumentException or System.IO.InvalidDataException)
                    {
                        batch.Block(suggestion);
                        failed++;
                    }
                }
                if(eligible.Count>4&&profiles.LateConfiguration==configuration)dirty=true;
                return applied+failed==0?"":$"Late windows: {applied} applied, {failed} failed. Open Workspace to approve or reapply.";
            });
            if(!disposed&&message.Length>0)notify(message);
        }
        catch(ObjectDisposedException) when(disposed){}
        catch(OperationCanceledException) when(disposed){}
        catch(Exception ex){if(!disposed)notify("Late-window processing failed ("+ex.GetType().Name+"). Use explicit Apply.");}
        finally{running=false;if(!disposed&&configuration is not null&&dirty)timer.Start();}
    }
    private void Detach()
    {
        timer.Stop();dirty=false;
        if(showHook!=0)Native.UnhookWinEvent(showHook);
        if(foregroundHook!=0)Native.UnhookWinEvent(foregroundHook);
        showHook=foregroundHook=0;
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;Detach();timer.Tick-=Tick;configuration=null;
    }
}
