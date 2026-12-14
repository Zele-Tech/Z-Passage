// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
namespace ZPassage;

internal sealed record PreviewEraseReview(string Account,long? Generation,string? ProfileId,GoogleDriveTransport.PreviewInventoryItem[] Objects);
// Separate from upload consent: an opted-out user must still be able to remove
// cloud previews. No local profile writes, no remote config deletion or sharing.
// Explicit current verified account and reviewed scope are mandatory.
internal sealed class GooglePreviewErase
{
    private readonly ProfileStore store;
    private readonly string account;
    private readonly GoogleDriveTransport drive;
    private GooglePreviewErase(ProfileStore store,string account,GoogleDriveTransport drive)
    {this.store=store;this.account=account;this.drive=drive;}
    internal static async Task<GooglePreviewErase> OpenAsync(ProfileStore store,GoogleDesktopClient client,CancellationToken ct)
    {
        var session=await GoogleDriveTransport.OpenBoundAsync(store,client,ct).ConfigureAwait(false);
        return new(store,session.AccountKey,session.Transport);
    }
    private long? Generation(){drive.EnsureCurrentAuthorization();return GoogleSyncState.Load(store,account)?.Generation;} // other account cannot access bound workspace
    internal async Task<PreviewEraseReview> PrepareAsync(string? profileId,bool explicitRequest,CancellationToken ct)
    {
        if(!explicitRequest)throw new InvalidOperationException("Explicit cloud erasure review required.");
        if(profileId is not null&&!System.Text.RegularExpressions.Regex.IsMatch(profileId,@"\A[a-f0-9]{32}\z"))throw new InvalidDataException("Invalid PLC ID.");
        var generation=Generation();
        var items=await drive.ReadPreviewInventoryAsync(true,ct).ConfigureAwait(false);
        if(Generation()!=generation)throw new InvalidOperationException("Workspace changed; review again.");
        return new(account,generation,profileId,items.Where(x=>profileId is null||x.ProfileId==profileId).ToArray());
    }
    internal async Task<(int Removed,int Remaining)> ApplyAsync(PreviewEraseReview review,bool explicitApproval,CancellationToken ct)
    {
        using var operation=GoogleOperationLease.Acquire(store);
        GooglePreviewIntent.RequireEmpty(store);
        if(!explicitApproval||review.Account!=account||review.Generation!=Generation())throw new InvalidOperationException("Cloud erasure review is stale or not approved.");
        // UI must stop/cancel active uploads on this PC before offering erase.
        // Other authorized devices can still upload; report remaining files,
        // do not promise global erasure while another opted-in PC is active.
        return await drive.EraseReviewedPreviewsAsync(review.ProfileId,review.Objects,true,ct).ConfigureAwait(false);
    }
}
