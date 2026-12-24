using Rf4.Ofcm.Api;
using HarmonyLib;

namespace Rf4.Ofcm.VisibleAnglers;

public sealed partial class VisibleAnglersMod
{
    private FishingFeed _feed = new();
    private bool _echo, _warned;
    private readonly Queue<(long Token, int Kind)> _captured = new();

    private void InstallFeed(Harmony hook)
    {
        // 25034: this receives a validated local channel event. No chat submit or transport call.
        Bind(typeof(ibopligjjbo), "peilhchjenn", new[] { typeof(string), typeof(epbgnjmmiem) }, nameof(ChannelMessage));
        void Bind(Type type, string method, Type[] signature, string observer)
        {
            try
            {
                var target = AccessTools.DeclaredMethod(type, method, signature) ?? throw new MissingMethodException(type.Name, method);
                hook.Patch(target, postfix: new HarmonyMethod(typeof(VisibleAnglersMod), observer));
            }
            catch (Exception error) { _context.Logger.Warn($"多人可见 · 公屏回调不可用 {observer}", error); }
        }
    }

    private void WarnFeed(Exception error)
    {
        if (_warned) return;
        _warned = true;
        _context.Logger.Warn("多人可见 · 公屏读取或显示失败，保留人物和车船同步", error.GetBaseException());
    }

    private static void ChannelMessage(ibopligjjbo __instance, epbgnjmmiem __1, bool __result)
    {
        var mod = _active;
        if (mod?._room == null || mod._echo || !__result || __1 == null) return;
        try
        {
            var profile = nnfmkefpbdi.dkbkbgdpfkk;
            if (profile?.ojkccoghaeh?.Pointer != __instance.Pointer) return;
            int actor = __1.chjhbckkicn, kind = (int)__1.fopbhlmkcpe;
            if (actor != profile.jfflfjglkhc || kind is not (3 or 4 or 5 or 6 or 7 or 10 or 30)) return;
            var stamp = __1.adhajflcpcd;
            if (stamp != 0)
            {
                if (mod._captured.Contains((stamp, kind))) return;
                if (mod._captured.Count == 64) mod._captured.Dequeue();
                mod._captured.Enqueue((stamp, kind));
            }
            string? key = null;
            if (kind == 3 && __1.nnkfohdfjlm is { Length: <= 16 } kv)
                foreach (var v in kv)
                {
                    if (v == null) continue;
                    if ((int)v.fopbhlmkcpe == 1) key = v.ghibbcgdhcp?.ToString();
                }
            mod._feed.Native(profile.jfflfjglkhc, actor, kind, key, Environment.TickCount64);
        }
        catch (Exception error) { mod.WarnFeed(error); }
    }

    private void ShowFeed(long now)
    {
        try
        {
            var profile = nnfmkefpbdi.dkbkbgdpfkk;
            var channel = profile?.ojkccoghaeh;
            if (channel == null || profile == null || _room == null) return;
            var self = profile.jfflfjglkhc;
            foreach (var (id, peer) in _room.Peers)
                if (peer.Pose.Notices != null) _feed.Receive(id, peer.Pose.Notices, self, now);
            // 25034 iginekkllok.mieojicjdjp appends to this channel's local history.
            // Zero leaves the online count intact. Native author resolution supplies the nickname.
            _feed.Flush(now, n =>
            {
                _echo = true;
                try
                {
                    channel.mieojicjdjp("", new epbgnjmmiem
                    {
                        chjhbckkicn = n.Actor, adhajflcpcd = DateTime.UtcNow.ToFileTimeUtc(),
                        fopbhlmkcpe = (gconpmgilga)0, imkkppbdall = n.Text
                    }, 0);
                }
                finally { _echo = false; }
            });
        }
        catch (Exception error) { WarnFeed(error); }
    }
}
