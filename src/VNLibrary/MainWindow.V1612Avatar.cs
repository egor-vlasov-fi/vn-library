using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Inbox;
using VNLibrary.Services;
using System.Net.Http;

namespace VNLibrary;

/// <summary>
/// v1.61.2 one avatar per account, shared with the Mini App through the VN Inbox (a 1.61.2 service; older ones are left alone).
/// <list type="bullet">
/// <item>Each side keeps when its avatar was chosen (Unix ms; the launcher's in profileAvatarUpdatedMs, an avatar from before 1.61.2
/// counts from its file's time). At a sync the newer one wins: a newer phone avatar (or its removal) replaces the local one; a newer
/// local one is uploaded. The service refuses an older picture too, so a PC that was off never puts back a replaced avatar.</item>
/// <item>Synced after a phone sync (at most once a minute), right after the avatar changes here, and when My Profile opens.</item>
/// <item>The account's @username comes with it and shows under the name in My Profile (none set: no line).</item>
/// <item>Friends' avatars need nothing here: the list already loads the address the service gives (it changes with the picture).</item>
/// </list>
/// </summary>
public partial class MainWindow
{
    private DateTime _acctSyncAt = DateTime.MinValue;
    private bool _acctSyncing;

    private long LocalAvatarMs()
    {
        if (S.Settings.ProfileAvatarUpdatedMs > 0) return S.Settings.ProfileAvatarUpdatedMs;
        if (S.Settings.ProfileAvatar is { Length: > 0 } rel && Path.Combine(S.Paths.Root, rel) is var full && File.Exists(full))
            return new DateTimeOffset(File.GetLastWriteTimeUtc(full)).ToUnixTimeMilliseconds();
        return 0;
    }

    /// <summary>The avatar was chosen or removed here (now): the next sync uploads it.</summary>
    private void NoteAvatarChanged(string how)
    {
        S.Settings.ProfileAvatarUpdatedMs = Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), LocalAvatarMs() + 1); // after the last synced one even if this PC's clock is behind
        S.SaveSettings();
        _ = SyncAccountProfileAsync($"avatar {how}", force: true);
    }

    private async Task SyncAccountProfileAsync(string how, bool force = false)
    {
        if (!PhoneInbox.Connected || _acctSyncing) return;
        if (!force && DateTime.UtcNow - _acctSyncAt < TimeSpan.FromSeconds(60)) return;
        _acctSyncing = true; _acctSyncAt = DateTime.UtcNow;
        var client = new AccountProfileClient(FriendsApi);
        try
        {
            var p = await client.GetAsync();
            if (p is null) { if (client.Unsupported) Log.Info("Account sync: this VN Inbox has no avatars yet (before 1.61.2)"); return; }
            if (S.Settings.ProfileHandle != p.Handle)
            {
                S.Settings.ProfileHandle = p.Handle; S.SaveSettings();
                Log.Info($"Account sync: username {(p.Handle is null ? "none" : "@" + p.Handle)}");
                if (ProfileOpen) RebuildProfileKeepFocus();
            }
            long local = LocalAvatarMs(), remote = p.Avatar.UpdatedMs;
            bool haveLocal = S.Settings.ProfileAvatar is { Length: > 0 };
            if (remote > local)
            {
                if (p.Avatar.Url is { Length: > 0 } url)
                {
                    var data = await client.DownloadAsync(url);
                    if (data is null) { Log.Warn("Account sync: the account's avatar couldn't be downloaded; the local one stays"); return; }
                    ApplySyncedAvatar(data, remote, p.Avatar.Source);
                }
                else if (haveLocal)
                {
                    var old = S.Settings.ProfileAvatar;
                    S.Settings.ProfileAvatar = null; S.Settings.ProfileAvatarSource = null; S.Settings.ProfileAvatarFraming = null;
                    S.Settings.ProfileAvatarUpdatedMs = remote; S.SaveSettings();
                    DeleteOldAvatar(old, null);
                    AvatarChangedHere();
                    Log.Info($"Account sync: the avatar was removed on the {p.Avatar.Source ?? "other side"} (newer, {remote}); initials here too");
                }
                else { S.Settings.ProfileAvatarUpdatedMs = remote; S.SaveSettings(); }
            }
            else if (local > remote)
            {
                byte[]? jpeg = haveLocal ? AvatarJpeg() : null;
                if (haveLocal && jpeg is null) return;
                var (result, now) = await client.PutAvatarAsync(jpeg, local);
                Log.Info($"Account sync: local avatar {(jpeg is null ? "removal" : $"({jpeg.Length / 1024} KB)")} → {result} (local {local}, account {now.UpdatedMs})");
                if (result == "older") { _acctSyncAt = DateTime.MinValue; } // the phone changed it meanwhile: the next sync takes it
            }
            else if (DebugHooks) Log.Info($"Account sync: avatar already the same ({local}) ({how})");
        }
        catch (Exception ex) when (ex is FriendsException or HttpRequestException or TaskCanceledException or IOException)
        { Log.Info($"Account sync: not now ({ex.Message})"); }
        finally { _acctSyncing = false; }
    }

    /// <summary>The round avatar as shown (the square copy), as a JPEG of at most 512 px.</summary>
    private byte[]? AvatarJpeg()
    {
        try
        {
            var full = Path.Combine(S.Paths.Root, S.Settings.ProfileAvatar!);
            var bi = new BitmapImage();
            bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(full); bi.DecodePixelWidth = 512; bi.EndInit(); bi.Freeze();
            var enc = new JpegBitmapEncoder { QualityLevel = 90 };
            enc.Frames.Add(BitmapFrame.Create(bi));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException or ArgumentException or InvalidOperationException)
        { Log.Warn($"Account sync: the avatar couldn't be read ({ex.Message})"); return null; }
    }

    private void ApplySyncedAvatar(byte[] data, long ms, string? source)
    {
        var dir = Path.Combine(S.Paths.Root, "profile");
        Directory.CreateDirectory(dir);
        var rel = Path.Combine("profile", $"avatar-account-{DateTime.UtcNow:yyyyMMddHHmmssfff}.img");
        File.WriteAllBytes(Path.Combine(S.Paths.Root, rel), data);
        var old = S.Settings.ProfileAvatar; var oldSrc = S.Settings.ProfileAvatarSource;
        S.Settings.ProfileAvatar = rel; S.Settings.ProfileAvatarSource = rel; S.Settings.ProfileAvatarFraming = null;
        S.Settings.ProfileAvatarUpdatedMs = ms;
        S.SaveSettings();
        DeleteOldAvatar(old, rel);
        if (oldSrc != old) DeleteOldAvatar(oldSrc, rel);
        AvatarChangedHere();
        Log.Info($"Account sync: avatar from the {source ?? "account"} ({data.Length / 1024} KB, set {ms}) replaces the local one");
    }

    private void AvatarChangedHere()
    {
        _avatarBmp = null; _avatarLoaded = null;
        UpdateProfileAvatar();
        if (ProfileOpen) RebuildProfileKeepFocus();
    }

    private void RebuildProfileKeepFocus()
    {
        var key = (Services.PadNavigator.FocusOf(this) as System.Windows.FrameworkElement)?.Tag as string;
        BuildProfile();
        Dispatcher.BeginInvoke(() => FocusProfile(key is { Length: > 4 } k && k.StartsWith("prof", StringComparison.Ordinal) ? k[4..] : "edit"), DispatcherPriority.Loaded);
    }
}
