// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace ZPassage;

public sealed partial class MainWindow
{
    private async Task<bool> ConfirmGoogleSyncConsentAsync(FrameworkElement? consentRoot=null, bool enablePasswords=false)
    {
        if(!ready||googleOperation||!GoogleTokenStore.Exists(store))return false;
        googleOperation=true;
        using var cancellation=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        googleBackgroundCancellation=cancellation;
        var ct=cancellation.Token;
        try{
            var client=GoogleDesktopClient.Load(store)??throw new InvalidOperationException();
            var coordinator=await GoogleSyncCoordinator.OpenAsync(store,client,ct);
            RememberGoogleProfile(coordinator.AccountProfile);
            GoogleSyncState? state=null;GoogleSyncState? previous=null;
            try{state=coordinator.InspectState();}
            catch(GoogleWorkspaceAccountMismatchException){
                previous=GoogleSyncState.InspectLocalBinding(store)??throw new InvalidOperationException();
                if(previous.PendingCommit is not null||GooglePreviewIntent.Read(store) is not null){
                    googleReconnectRequired=true;GoogleAccountPresentation.Log(store,"previous account has a pending transfer");return false;
                }
            }
            bool switching=previous is not null;
            bool previews=GooglePreviewPreference.Load(store);
            bool needsBinding=state is null&&!switching;
            bool needsPreview=previews&&(switching||state?.PreviewConsent!=true);
            bool needsPasswords=enablePasswords&&!GooglePasswordSync.IsAllowed(store,coordinator.AccountKey);
            if(!needsBinding&&!needsPreview&&!switching&&!needsPasswords)return true;
            string text=(needsBinding||switching)?T("Nazivi PLC-ova, IP adrese, portovi i odabrane postavke sinkroniziraju se u privatnu mapu aplikacije na ovom Google računu.","PLC names, IP addresses, ports and selected settings sync to this Google account's private app folder."):"";
            if(switching)text=T("Odabran je drugi Google račun. Pokreni novu sinkronizaciju na tom računu uz trenutačne PLC profile na računalu.","A different Google account was selected. Start a new sync on that account with the current PLC profiles on this PC.")+"\n\n"+text;
            if(needsPasswords)text+="\n\n"+T("Spremljene PLC lozinke šifriraju se prije prijenosa na Drive. Z-Passage ih automatski otključava na računalima na kojima se prijaviš ovim Google računom.","Saved PLC passwords are encrypted before upload to Drive. Z-Passage unlocks them automatically on computers where you sign in with this Google account.");
            if(needsPreview)text+="\n\n"+T("HMI snimke mogu sadržavati povjerljive podatke. Potvrdi samo ako imaš dopuštenje. Snimke se prenose automatski samo po potrebi.","HMI previews may contain confidential information. Confirm only if authorized. Previews transfer automatically only when needed.");
            if(!ready||(consentRoot??Root).XamlRoot is null)return false;
            var dialog=new ContentDialog{FlowDirection=Root.FlowDirection,XamlRoot=(consentRoot??Root).XamlRoot,Title=T("Dopusti sinkronizaciju","Allow synchronization"),Content=new TextBlock{Text=text.Trim(),TextWrapping=TextWrapping.Wrap},PrimaryButtonText=T("Dopusti","Allow"),CloseButtonText=T("Odustani","Cancel"),DefaultButton=ContentDialogButton.Close};
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary||!ready)return false;
            ct.ThrowIfCancellationRequested();
            if(switching)coordinator.SwitchAccount(previous!.Account,previous.Generation,true);
            else if(needsBinding)coordinator.Bind(true);
            if(needsPreview)coordinator.SetPreviewConsent(true);
            if(needsPasswords){
                using var lease=GoogleOperationLease.Acquire(store);
                if(coordinator.InspectState() is null)return false;
                GooglePasswordSync.Allow(store,coordinator.AccountKey);
            }
            return true;
        }catch(GoogleWorkspaceAccountMismatchException){
            googleReconnectRequired=true;GoogleAccountPresentation.Log(store,"account consent mismatch");
            return false;
        }catch(Exception error){SetGoogleFailure(error,"account consent");return false;}
        finally{googleBackgroundCancellation=null;googleOperation=false;refreshGoogleSettings?.Invoke();}
    }
}
