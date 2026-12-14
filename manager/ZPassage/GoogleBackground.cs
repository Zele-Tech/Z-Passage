// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
namespace ZPassage;

public sealed partial class MainWindow
{
    private DateTimeOffset nextGoogleSweep=DateTimeOffset.UtcNow.AddSeconds(15);
    private DateTimeOffset? googleLocalChangeDue;
    private void ScheduleGoogleSync() => googleLocalChangeDue=DateTimeOffset.UtcNow.AddSeconds(3);
    private CancellationTokenSource? googleBackgroundCancellation;
    private bool googleReconnectRequired;
    private bool googlePasswordReconnectRequired;
    private bool googlePasswordSyncUnavailable;
    private GoogleDriveTransport.AccountProfile? googleAccountProfile;
    private DateTimeOffset? lastGoogleSync;
    private void RememberGoogleProfile(GoogleDriveTransport.AccountProfile? profile)
    {
        if(profile is null)return;
        var cached=GoogleAccountPresentation.Load(store);
        if(googleAccountProfile?.AccountKey!=profile.AccountKey){
            lastGoogleSync=cached?.Profile.AccountKey==profile.AccountKey?cached.LastSync:null;
            googlePasswordReconnectRequired=false;
            googlePasswordSyncUnavailable=false;
        }
        googleAccountProfile=profile;googleReconnectRequired=false;
        GoogleAccountPresentation.Save(store,profile,lastGoogleSync);
    }
    private async Task ReadGoogleIdentityAsync(CancellationToken ct)
    {
        var client=GoogleDesktopClient.Load(store)??throw new InvalidOperationException();
        var session=await GoogleDriveTransport.OpenBoundAsync(store,client,ct);
        RememberGoogleProfile(session.Transport.Profile);
    }
    private void SetGoogleFailure(Exception error,string stage,bool pausedForSettings=false)
    {
        if(error is GoogleReauthorizationRequiredException)googleReconnectRequired=true;
        if(!pausedForSettings)GoogleAccountPresentation.Log(store,stage,error);
    }
    private Action? refreshGoogleSettings;
    
    private enum SyncFeedback { Idle, Running, Success, Warning }
    private SyncFeedback googleSyncFeedback;
    private async Task RunGoogleSyncNowAsync(Microsoft.UI.Xaml.FrameworkElement? consentRoot = null)
    {
        if(googleOperation)return;
        if(!await ConfirmGoogleSyncConsentAsync(consentRoot))return;
        await GoogleBackgroundTickAsync(manual: true);
    }
    private void ReloadSyncedConfiguration()
    {
        if (!ready) return;
        var previous = config;
        config = store.Load();
        if (previous.Theme != config.Theme)
            ProfileStore.AtomicWrite(Path.Combine(store.Root, "theme-v1.txt"), System.Text.Encoding.UTF8.GetBytes(config.Theme));
        if (previous.AutoReconnect != config.AutoReconnect || previous.RetrySeconds != config.RetrySeconds || previous.RetryLimit != config.RetryLimit)
            DeviceViewerSettings.PublishAll(store);
        ApplyLanguage();
        settingsEditor?.RefreshSyncedSettings?.Invoke(config);
        ConfigureTray();
        RefreshList();
    }
    // One periodic, cancellable transaction; never prompts
    // on a routine image, never launches a PLC, never blocks offline use.
    private async Task GoogleBackgroundTickAsync(bool manual=false)
    {
        if(!ready||googleOperation||settingsEditor is { RefreshSyncedSettings: null }||
           (!manual&&DateTimeOffset.UtcNow<nextGoogleSweep&&
            (googleLocalChangeDue is null||DateTimeOffset.UtcNow<googleLocalChangeDue.Value)))return;
        nextGoogleSweep=DateTimeOffset.UtcNow.AddMinutes(5);
        if(!GoogleTokenStore.Exists(store)||googleReconnectRequired)return;
        googleOperation=true;googleLocalChangeDue=null;
        googleSyncFeedback=SyncFeedback.Running;refreshGoogleSettings?.Invoke();

        string stage="account";
        using var cancellation=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        googleBackgroundCancellation=cancellation;
        var ct=cancellation.Token;
        try{
            var client=GoogleDesktopClient.Load(store);
            if(client is null){googleReconnectRequired=true;GoogleAccountPresentation.Log(store,"missing client configuration");return;}
            var session=await GoogleDriveTransport.OpenBoundAsync(store,client,ct);
            RememberGoogleProfile(session.Transport.Profile);
            stage="profiles";
            var coordinator=GoogleSyncCoordinator.FromSession(store,session.AccountKey,session.Transport);
            var state=coordinator.InspectState();
            if(state is null){GoogleAccountPresentation.Log(store,"account consent required");return;}
            // Resolve preview retry before attempting a new configuration write.
            if(GooglePreviewIntent.Read(store) is { } pendingPreview){
                if(!state.PreviewConsent||!GooglePreviewPreference.Load(store))
                    GooglePreviewIntent.Abandon(store,session.AccountKey,true,pendingPreview,session.Transport.EnsureCurrentAuthorization);
                else {
                    var recovery=GooglePreviewSyncCoordinator.FromSession(store,session.AccountKey,session.Transport);
                    await recovery.RecoverAsync(true,ct,pendingPreview,automatic:true);
                }
                state=coordinator.InspectState()!;
            }
            if(state.PendingCommit is not null){
                await coordinator.RecoverAutomaticallyAsync(ct);
                state=coordinator.InspectState()!;
                ReloadSyncedConfiguration();
            }
            var review=coordinator.ResolveAutomatically(await coordinator.PrepareAsync(ct));
            bool alreadyCurrent=state.PendingCommit is null&&review.LocallyRemovedPlcIds.Length==0&&review.CanAdoptExistingHead&&review.Branches.Heads.Length==1&&state.BaselineCommitId==review.Branches.Heads[0]&&GoogleSyncFinalization.SameProjection(review.Local,review.Merge!.Cloud!);
            ct.ThrowIfCancellationRequested();
            if(!alreadyCurrent){
                await coordinator.ApplyAsync(review,true,true,ct);
                ReloadSyncedConfiguration();
            }
            if(!ready)return;
            if(GooglePasswordSync.IsAllowed(store,session.AccountKey)){
                try {
                    if(await GooglePasswordSync.RunAsync(store,session.Transport,session.AccountKey,ct)&&ready)
                        ReloadSyncedConfiguration();
                    googlePasswordReconnectRequired=false;
                    googlePasswordSyncUnavailable=false;
                } catch(GooglePasswordIdentityRequiredException){
                    googlePasswordReconnectRequired=true;
                    googlePasswordSyncUnavailable=false;
                } catch(Exception error) when(!ct.IsCancellationRequested){
                    googlePasswordSyncUnavailable=true;
                    GoogleAccountPresentation.Log(store,"password synchronization",error);
                }
            }
            if(GooglePreviewPreference.Load(store)&&coordinator.InspectState()?.PreviewConsent==true){
                stage="previews";
                var previews=GooglePreviewSyncCoordinator.FromSession(store,session.AccountKey,session.Transport);
                var result=await previews.SyncAllAsync(ct);
                if(result.Downloaded>0&&ready)await RefreshPreviewsAsync();
            }
            ct.ThrowIfCancellationRequested();
            if (googlePasswordSyncUnavailable || googlePasswordReconnectRequired) return;
            lastGoogleSync=DateTimeOffset.Now;
            if(googleAccountProfile is not null)GoogleAccountPresentation.Save(store,googleAccountProfile,lastGoogleSync);
            googleSyncFeedback=SyncFeedback.Success;

            // Retain verified ancestry; compact only near limits, one bounded action per cycle.
            // Do not turn a maintenance failure into a claim that profile transfer failed.
            if(ready&&settingsEditor is null&&!ct.IsCancellationRequested&&review.Graph.Length>1){
                try{
                    var hint=GoogleConfigRetention.Plan(review.Graph);
                    if(!hint.NearCapacity&&hint.Action!=ConfigRetentionAction.PruneCovered)return;
                    var retention=await coordinator.PrepareRetentionAsync(ct);
                    if(retention.Plan.NearCapacity&&retention.Plan.Action==ConfigRetentionAction.CreateCheckpoint)
                        await coordinator.PublishCheckpointAsync(retention,true,ct);
                    else if(retention.Plan.Action==ConfigRetentionAction.PruneCovered)
                        await coordinator.PruneReviewedHistoryAsync(retention,true,ct);
                }catch{ /* Maintenance is optional; confirmed sync remains successful. */ }
            }
        }catch(GoogleWorkspaceAccountMismatchException){googleReconnectRequired=true;GoogleAccountPresentation.Log(store,"account change requires consent");}
        catch(Exception error){SetGoogleFailure(error,stage,ct.IsCancellationRequested&&settingsEditor is not null);}
        finally{if(googleSyncFeedback==SyncFeedback.Running)googleSyncFeedback=SyncFeedback.Warning;googleBackgroundCancellation=null;googleOperation=false;refreshGoogleSettings?.Invoke();nextGoogleSweep=DateTimeOffset.UtcNow.AddMinutes(5);}
    }
}
