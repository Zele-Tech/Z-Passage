// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace ZPassage;

public sealed partial class MainWindow
{
    private bool googleOperation;
    private (StackPanel Panel, ToggleSwitch Preview, Action Dispose) CreateGoogleSection(SettingsEditorWindow editor)
    {
        var panel = new StackPanel { Spacing = 12 };
        // Native theme resources follow dark, light, system and high contrast.
        Border Card(UIElement child, double padding = 16) {
            Border card;
            try { card=(Border)XamlReader.Load("""
                <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Background="{ThemeResource CardBackgroundFillColorDefaultBrush}" BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}" BorderThickness="1" CornerRadius="8" Padding="16" />
                """); } catch { card=new Border { CornerRadius=new CornerRadius(8), Padding=new Thickness(16), BorderThickness=new Thickness(1) }; }
            card.Padding = new Thickness(padding);
            card.Child=child;return card;
        }
        TextBlock Caption(string text) => new() { Text=text, TextWrapping=TextWrapping.Wrap, FontSize=13, Opacity=.75 };
        TextBlock Heading(string text) => new() { Text=text, TextWrapping=TextWrapping.Wrap, FontSize=16, FontWeight=Microsoft.UI.Text.FontWeights.SemiBold };
        var cached=GoogleAccountPresentation.Load(store);
        if(googleAccountProfile is null&&cached is not null){googleAccountProfile=cached.Profile;lastGoogleSync=cached.LastSync;}
        var accountCard=new StackPanel{Spacing=10};
        accountCard.Children.Add(Heading(T("Google račun","Google account")));
        var status = Caption("");
        var picture = new PersonPicture { Width=72,Height=72,VerticalAlignment=VerticalAlignment.Center };
        var accountName = new TextBlock { FontSize=22,TextWrapping=TextWrapping.Wrap,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold };
        var accountEmail = Caption(""); accountEmail.IsTextSelectionEnabled=true; accountEmail.FlowDirection=FlowDirection.LeftToRight;
        var accountText=new StackPanel { Spacing=3,VerticalAlignment=VerticalAlignment.Center };
        accountText.Children.Add(accountName);accountText.Children.Add(accountEmail);
        var accountRow=new Grid { ColumnSpacing=16,Visibility=Visibility.Collapsed };
        accountRow.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        accountRow.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        accountRow.Children.Add(picture);Grid.SetColumn(accountText,1);accountRow.Children.Add(accountText);
        Uri? displayedPhoto=null;
        var lastSync=Caption("");
        var info = new TextBlock { Text = T("Poveži Google račun za automatsku sinkronizaciju.","Connect Google for automatic sync."), TextWrapping = TextWrapping.Wrap };
        var preview = new ToggleSwitch { Header = T("Dopusti cloud HMI snimke", "Allow cloud HMI previews"), OnContent=T("Uključeno","On"), OffContent=T("Isključeno","Off"), IsOn = GooglePreviewPreference.Load(store) };
        var warning = Caption(T("Snimke se prenose samo po potrebi. Uključi samo ako imaš dopuštenje za dijeljenje.", "Previews are transferred only when needed. Enable only if authorized. One-time account consent is required."));
        var signIn = new Button { Content = T("Prijavi se s Google računom", "Sign in with Google"), MinHeight=40,
            Padding=new Thickness(12,8,12,8), CornerRadius=new CornerRadius(4), BorderThickness=new Thickness(1),
            Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255,255,255,255)),
            BorderBrush=new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255,116,119,117)),
            Foreground=new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255,31,31,31)) };
        // Keep the branded surface and its label paired in each WinUI button state.
        signIn.Resources["ButtonBackgroundPointerOver"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 240, 244, 249));
        signIn.Resources["ButtonBackgroundPressed"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 225, 232, 240));
        signIn.Resources["ButtonBackgroundDisabled"] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 228, 228, 228));
        signIn.Resources["ButtonBorderBrushPointerOver"] = signIn.BorderBrush;
        signIn.Resources["ButtonBorderBrushPressed"] = signIn.BorderBrush;
        var signInLabel=new TextBlock{Foreground=signIn.Foreground,VerticalAlignment=VerticalAlignment.Center,FontSize=14,FontWeight=Microsoft.UI.Text.FontWeights.Medium,TextWrapping=TextWrapping.Wrap};
        var signInLogo=new Image{Width=20,Height=20,Visibility=Visibility.Collapsed,Stretch=Microsoft.UI.Xaml.Media.Stretch.Uniform};
        var signInContent=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10};
        signInContent.Children.Add(signInLogo);signInContent.Children.Add(signInLabel);signIn.Content=signInContent;
        var disconnect = new Button { Content = T("Odspoji Google račun", "Disconnect Google account") };
        var syncNow = new Button { Content = T("Sinkroniziraj sada", "Sync now") };
        var enablePasswords = new Button { Content = T("Uključi sinkronizaciju lozinki", "Enable password sync") };
        var passwordStatus = Caption("");
        var syncCard=new StackPanel{Spacing=6};
        var syncRow=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10};
        var rotation=new Microsoft.UI.Xaml.Media.RotateTransform();
        var syncProgress=new FontIcon{FontFamily=new Microsoft.UI.Xaml.Media.FontFamily("Segoe MDL2 Assets"),Glyph="\uE895",FontSize=20,Width=24,Height=24,RenderTransform=rotation,RenderTransformOrigin=new Windows.Foundation.Point(.5,.5),Visibility=Visibility.Collapsed};
        var syncAnimation=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
        syncAnimation.Tick+=(_,_)=>rotation.Angle=(rotation.Angle+18)%360;
        var syncMark=new FontIcon{FontFamily=new Microsoft.UI.Xaml.Media.FontFamily("Segoe MDL2 Assets"),FontSize=20,Visibility=Visibility.Collapsed};
        var syncDetail=Caption("");syncDetail.Visibility=Visibility.Collapsed;
        bool manualBusy=false;
        var syncSurface=Card(syncCard, 10);
        var cancel = new Button { Content = T("Otkaži prijavu", "Cancel sign-in"), IsEnabled = false };
        var actions = new StackPanel { Spacing = 8 };
        // Use the local Google mark without tinting it.
        async Task LoadGoogleMark(){
            try{
                var file=await Windows.Storage.StorageFile.GetFileFromPathAsync(Path.Combine(AppContext.BaseDirectory,"Assets","GoogleG.png"));
                using var stream=await file.OpenReadAsync();
                var bitmap=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();await bitmap.SetSourceAsync(stream);
                if(bitmap.PixelWidth!=bitmap.PixelHeight)return;
                signInLogo.Source=bitmap;signInLogo.Visibility=Visibility.Visible;
            }catch{ /* text-only fallback for development builds */ }
        }
        _=LoadGoogleMark();
        actions.Children.Add(signIn); actions.Children.Add(disconnect); actions.Children.Add(cancel);
        var detail = Caption(""); detail.Visibility=Visibility.Collapsed;
        CancellationTokenSource? operation = null,identityOperation=null; bool closed = false,identityRequested=false;
        void Dispose()
        {
            closed = true;
            operation?.Cancel();
            identityOperation?.Cancel();
            syncAnimation.Stop();
            if (refreshGoogleSettings == Refresh) refreshGoogleSettings = null;
        }
        void Refresh() {
            bool configured = false, saved = GoogleTokenStore.Exists(store);
            try { configured = GoogleDesktopClient.Load(store) is not null; } catch { }
            var profile=saved?googleAccountProfile:null;
            accountRow.Visibility=saved?Visibility.Visible:Visibility.Collapsed;
            accountName.Text=profile is null?T("Google račun","Google account"):string.IsNullOrWhiteSpace(profile.DisplayName)?T("Google račun","Google account"):profile.DisplayName;
            accountEmail.Text=profile?.EmailAddress??"";
            accountEmail.Visibility=string.IsNullOrWhiteSpace(accountEmail.Text)?Visibility.Collapsed:Visibility.Visible;
            picture.DisplayName=profile is null?"Google":!string.IsNullOrWhiteSpace(profile.DisplayName)?profile.DisplayName:profile.EmailAddress;
            if(displayedPhoto!=profile?.PhotoUri){
                displayedPhoto=profile?.PhotoUri;
                picture.ProfilePicture=null;
                if(displayedPhoto is not null)try{picture.ProfilePicture=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(displayedPhoto);}catch{ /* initials remain available */ }
            }
            bool reconnect=saved&&(!configured||googleReconnectRequired);
            status.Text=saved?reconnect?(!configured?T("Odspoji i ponovno poveži račun.","Disconnect and reconnect your account."):T("Ponovno poveži račun.","Reconnect your account.")):T("Račun povezan.","Account connected."):T("Google račun nije povezan.","Google account is not connected.");
            info.Visibility=saved?Visibility.Collapsed:Visibility.Visible;
            lastSync.Text=saved?(lastGoogleSync is DateTimeOffset time?time.ToLocalTime().ToString("g"):"—"):"—";
            signInLabel.Text=reconnect?T("Ponovno poveži račun","Reconnect account"):T("Prijavi se s Google računom", "Sign in with Google");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(signIn, signInLabel.Text);
            signIn.IsEnabled = (!saved||(reconnect&&configured)) && !googleOperation&&!manualBusy;
            disconnect.IsEnabled = saved && !googleOperation&&!manualBusy;
            syncNow.IsEnabled = configured && saved && !googleOperation&&!reconnect;
            cancel.IsEnabled = operation is not null && googleOperation;
            signIn.Visibility=!saved||(reconnect&&configured)?Visibility.Visible:Visibility.Collapsed;
            syncNow.Visibility=saved&&!reconnect?Visibility.Visible:Visibility.Collapsed;
            disconnect.Visibility=saved?Visibility.Visible:Visibility.Collapsed;
            cancel.Visibility=cancel.IsEnabled?Visibility.Visible:Visibility.Collapsed;
            syncNow.IsEnabled &= !manualBusy;
            bool passwordsEnabled = profile is not null && GooglePasswordSync.IsAllowed(store, profile.AccountKey);
            enablePasswords.Content = googlePasswordReconnectRequired ? T("Ponovno poveži račun","Reconnect account") :
                T("Uključi sinkronizaciju lozinki","Enable password sync");
            enablePasswords.Visibility = configured && profile is not null && !reconnect &&
                (!passwordsEnabled || googlePasswordReconnectRequired) ? Visibility.Visible : Visibility.Collapsed;
            enablePasswords.IsEnabled = !googleOperation && !manualBusy;
            passwordStatus.Text = googlePasswordSyncUnavailable ?
                T("PLC lozinke trenutačno se ne mogu sinkronizirati. Z-Passage će pokušati ponovno.","PLC passwords could not be synced. Z-Passage will retry.") :
                googlePasswordReconnectRequired ?
                    T("Za sinkronizaciju PLC lozinki ponovno se prijavi istim Google računom.","To sync PLC passwords, sign in again with the same Google account.") :
                    passwordsEnabled ? T("Spremljene PLC lozinke sinkroniziraju se šifrirano.","Saved PLC passwords sync with encryption.") : "";
            passwordStatus.Visibility = string.IsNullOrEmpty(passwordStatus.Text) ? Visibility.Collapsed : Visibility.Visible;
            preview.IsEnabled=!googleOperation&&!manualBusy;
            bool running=manualBusy||googleSyncFeedback==SyncFeedback.Running;
            syncProgress.Visibility=running?Visibility.Visible:Visibility.Collapsed;
            if(running&&!syncAnimation.IsEnabled)syncAnimation.Start();
            else if(!running){syncAnimation.Stop();rotation.Angle=0;}
            syncMark.Visibility=!running&&(googleSyncFeedback is SyncFeedback.Success or SyncFeedback.Warning)?Visibility.Visible:Visibility.Collapsed;
            syncMark.Glyph=googleSyncFeedback==SyncFeedback.Success?"\uE73E":"\uE7BA";
            syncMark.Foreground=new Microsoft.UI.Xaml.Media.SolidColorBrush(googleSyncFeedback==SyncFeedback.Success?Windows.UI.Color.FromArgb(255,22,163,74):Windows.UI.Color.FromArgb(255,234,179,8));
            syncDetail.Text=googleSyncFeedback switch
            {
                SyncFeedback.Warning => T("Sinkronizacija nije uspjela. Pokušaj ponovno.","Synchronization failed. Try again."),
                _ => ""
            };
            syncDetail.Visibility=!running&&!string.IsNullOrEmpty(syncDetail.Text)?Visibility.Visible:Visibility.Collapsed;
            syncSurface.Visibility=saved?Visibility.Visible:Visibility.Collapsed;
            if(saved&&configured&&profile is null&&!googleOperation&&!manualBusy&&!identityRequested&&!closed&&!reconnect){identityRequested=true;_ = LoadIdentity();}
        }
        async Task LoadIdentity(){
            googleOperation=true;
            using var cancellation=new CancellationTokenSource(TimeSpan.FromSeconds(45));
            identityOperation=cancellation;
            Refresh();
            try{await ReadGoogleIdentityAsync(cancellation.Token);}
            catch(Exception error){if(!closed)SetGoogleFailure(error,"account identity");}
            finally{identityOperation=null;googleOperation=false;if(!closed)Refresh();}
        }
        void Detail(string text){detail.Text=text;detail.Visibility=string.IsNullOrEmpty(text)?Visibility.Collapsed:Visibility.Visible;}
        // Account actions are explicit and immediate, separate from the settings Save button.
        async Task Run(bool connect) {
            if (googleOperation||manualBusy) return;
            bool startSync=false;
            googleOperation = true; operation = new CancellationTokenSource();
            var ct = operation.Token;
            Refresh(); Detail(connect ? T("Dovrši prijavu u pregledniku.", "Complete authorization in your browser.") : "");
            try {
                using var lease=GoogleOperationLease.Acquire(store);
                GoogleDesktopClient? client = null;
                try { client = GoogleDesktopClient.Load(store); } catch (InvalidDataException) { } catch when (!connect) { }
                if (connect) {
                    identityRequested=true;
                    if (client is null) {
                        Detail(T("Prvo odaberi Google Desktop OAuth JSON iz Google Cloud Consolea.","First select the Desktop OAuth JSON from Google Cloud Console."));
                        var picker=new Windows.Storage.Pickers.FileOpenPicker();
                        picker.FileTypeFilter.Add(".json");
                        WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(editor));
                        var selected=await picker.PickSingleFileAsync();
                        ct.ThrowIfCancellationRequested();
                        if(selected is null) { Detail(T("Prijava nije pokrenuta.","Sign-in was not started."));return; }
                        client=GoogleDesktopClient.ImportLocal(store,selected.Path);
                    }
                    Detail(T("Dovrši prijavu u pregledniku.","Complete authorization in your browser."));
                    // Also handles installations that disconnected using an older version.
                    if (!GoogleTokenStore.Exists(store)) GoogleSyncState.ResetLocalWorkspace(store);
                    await GoogleOAuth.SignInAsync(store, client, ct, config.Language);
                    if(!closed) {
                        try { editor.Activate(); new ManagerWindowActivation(WinRT.Interop.WindowNative.GetWindowHandle(editor), store.Root).Show(); }
                        catch { /* Foreground activation is best effort; never invalidate sign-in. */ }
                    }
                    GoogleAccountPresentation.Clear(store);googleAccountProfile=null;lastGoogleSync=null;googleReconnectRequired=false;googleSyncFeedback=SyncFeedback.Idle;
                    Detail(T("Račun povezan.", "Account connected.")); startSync=true;
                } else {
                    // Sign out on this PC only. Revocation in Google account settings is separate.
                    GoogleTokenStore.Delete(store);
                    GoogleSyncState.ResetLocalWorkspace(store);
                    GoogleAccountPresentation.Clear(store);googleReconnectRequired=false;
                    googleAccountProfile=null;lastGoogleSync=null;identityRequested=false;
                    googleSyncFeedback=SyncFeedback.Idle;
                    Detail("");
                }
            } catch (OperationCanceledException) { Detail(T("Radnja otkazana ili je isteklo vrijeme.", "Operation cancelled or timed out.")); }
            catch (InvalidDataException) { Detail(T("Odaberi valjani Desktop OAuth JSON iz Google Cloud Consolea.", "Select a valid Desktop OAuth JSON from Google Cloud Console.")); }
            catch(Exception error) { GoogleAccountPresentation.Log(store,"account action",error);Detail(T("Prijava nije dovršena. Pokušaj ponovno.", "Sign-in was not completed. Try again.")); }
            finally { operation.Dispose(); operation = null; googleOperation = false; if (!closed) Refresh(); }
            if(startSync&&!closed){
                Detail("");
                try {
                    // Stay on the account page after sign-in. Only first-use consent is interactive.
                    GooglePreviewPreference.Save(store,preview.IsOn);
                    if(await ConfirmGoogleSyncConsentAsync((FrameworkElement)editor.Content,enablePasswords:true)&&!closed){
                        nextGoogleSweep=DateTimeOffset.MinValue;
                        await GoogleBackgroundTickAsync(manual:true);
                    }
                } catch(Exception error){GoogleAccountPresentation.Log(store,"account consent",error);}
                if(!closed)Refresh();
            }
        }
        async Task StartSync(){
            if(googleOperation||manualBusy||closed)return;
            manualBusy=true;googleSyncFeedback=SyncFeedback.Idle;Refresh();
            try{
                if(closed)return;
                await GoogleBackgroundTickAsync(manual:true);
                if(googleSyncFeedback==SyncFeedback.Idle)googleSyncFeedback=SyncFeedback.Warning;
            }catch(Exception error){googleSyncFeedback=SyncFeedback.Warning;SetGoogleFailure(error,"manual synchronization");}
            finally{manualBusy=false;if(!closed)Refresh();}
        }
        signIn.Click += async (_, _) => await Run(true);
        enablePasswords.Click += async (_, _) => await Run(true);
        disconnect.Click += async (_, _) => await Run(false);
        cancel.Click += (_, _) => operation?.Cancel();
        accountCard.Children.Add(accountRow);accountCard.Children.Add(status);accountCard.Children.Add(info);accountCard.Children.Add(actions);accountCard.Children.Add(detail);
        panel.Children.Add(Card(accountCard));
        syncCard.Children.Add(Heading(T("Automatska sinkronizacija","Automatic synchronization")));
        syncCard.Children.Add(Caption(T("PLC profili i postavke sinkroniziraju se automatski.","PLC profiles and settings sync automatically.")));
        syncCard.Children.Add(passwordStatus);
        syncCard.Children.Add(enablePasswords);
        var lastSyncRow = new Grid { ColumnSpacing = 8 };
        lastSyncRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        lastSyncRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        lastSyncRow.Children.Add(Caption(T("Posljednja uspješna sinkronizacija","Last successful synchronization")));
        Grid.SetColumn(lastSync, 1);
        lastSync.VerticalAlignment = VerticalAlignment.Center;
        lastSyncRow.Children.Add(lastSync);
        syncCard.Children.Add(lastSyncRow);
        syncRow.Children.Add(syncNow);syncRow.Children.Add(syncProgress);syncRow.Children.Add(syncMark);
        syncCard.Children.Add(syncRow);syncCard.Children.Add(syncDetail);
        syncNow.Click += async (_, _) => await StartSync();
        panel.Children.Add(syncSurface);
        var previewCard=new StackPanel{Spacing=8};previewCard.Children.Add(preview);previewCard.Children.Add(warning);panel.Children.Add(Card(previewCard));
        refreshGoogleSettings=Refresh; Refresh(); return (panel, preview, Dispose);
    }
}
