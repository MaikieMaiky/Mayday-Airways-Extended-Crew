using System;
using Mayday;
using Mayday.UI;
using Mirror;
using TMPro;
using UnityEngine;

namespace MorePlayer
{
    // A native modal participates in the game's Back stack and restores menu focus.
    public sealed class CrewCenter : UIScreen
    {
        private static readonly Vector2 Center = new Vector2(.5f,.5f);
        internal Action RefreshContent, ToggleAutomatic, ToggleChannel, Uninstall, Check;
        internal bool ShowRoomFirst;
        private UIButton _room, _maintenance, _help, _close, _automatic, _channel, _remove, _action;
        private UIText _title, _version, _headline, _body, _limitLabel, _roomInfo, _guide;
        private UISelector _limit;
        private RectTransform _roomPage, _updatePage;
        private bool _host;
        private int _count = -1;
        private static string L(string zh, string en) => Loc.Lang == "schinese" ? zh : en;

        private static UIButton Button(Transform root, string name, Action click, float x, float y,
            float width, ButtonStyle style = ButtonStyle.Secondary)
        {
            var b = UIF.Button(root,name," ",click,style,width,54,null,22,14);
            UIF.At((RectTransform)b.transform,Center,new Vector2(x,y),new Vector2(width,54));
            b.Label.PlainOnly().AutoSize(14);
            return b;
        }

        private static UIText Text(Transform root, string name, float y, float size, float height, bool heading = false)
        {
            var t = UIF.Text(root,name," ",size,heading ? UITheme.Ink : UITheme.InkSoft,
                TextAlignmentOptions.Left,heading,!heading).PlainOnly();
            t.AutoSize(16);
            UIF.At(t.Rect,Center,new Vector2(0,y),new Vector2(660,height));
            return t;
        }

        protected override void Build()
        {
            UIF.Dimmer(Rt,.65f);
            var fit = FitHost(new Vector2(780,620));
            Card = UIF.Panel(fit,"CrewCenterCard",UITheme.Paper,24f,true,true).Root;
            UIF.At(Card,Center,Vector2.zero,new Vector2(748,580));
            _title = Text(Card,"Title",228,38,54,true);
            _version = Text(Card,"Version",228,20,40);
            _version.Align = TextAlignmentOptions.Right;
            _room = Button(Card,"Room",() => Page(_room),-228,149,204);
            _maintenance = Button(Card,"Maintenance",() => Page(_maintenance),0,149,228);
            _help = Button(Card,"Help",() => Page(_help),228,149,204);
            // Ghost shares the card surface and makes the navigation action hard to discover.
            // Secondary keeps the native hover, pressed and disabled states while adding a
            // distinct button surface that remains consistent with the rest of the menu.
            _close = Button(Card,"Back",Close,-259,-222,142,ButtonStyle.Secondary);

            _roomPage = UIF.Stretch(UIF.Rect("RoomPage",Card));
            _limitLabel = Text(_roomPage,"LimitLabel",45,28,58,true);
            var options = new string[MaxPlayersCore.MaxLimit - MaxPlayersCore.MinLimit + 1];
            for (int i=0; i<options.Length; i++) options[i] = (i+MaxPlayersCore.MinLimit).ToString();
            _limit = UIF.Selector(_roomPage,"CrewCenterLimit",options,0,ChangeLimit,212);
            _limit.wrap = false;
            UIF.At((RectTransform)_limit.transform,Center,new Vector2(220,45),new Vector2(212,54));
            _roomInfo = Text(_roomPage,"Members",-73,23,140);
            _guide = Text(Card,"Guide",-35,23,244);

            _updatePage = UIF.Stretch(UIF.Rect("UpdatePage",Card));
            _headline = Text(_updatePage,"Status",64,30,50,true);
            _body = Text(_updatePage,"Description",-22,21,114);
            _automatic = Button(_updatePage,"Auto",ToggleAutomatic,-170,-128,320);
            _channel = Button(_updatePage,"Channel",ToggleChannel,170,-128,320);
            _remove = Button(_updatePage,"Uninstall",Uninstall,-76,-222,184);
            _action = Button(_updatePage,"Check",Check,182,-222,296,ButtonStyle.Primary);
        }

        protected override void OnOpen()
        {
            Page(ShowRoomFirst ? _room : _maintenance);
            RefreshContent();
        }

        private void Page(UIButton tab)
        {
            _roomPage.gameObject.SetActive(tab == _room);
            _updatePage.gameObject.SetActive(tab == _maintenance);
            _guide.gameObject.SetActive(tab == _help);
            foreach (var button in new[]{_room,_maintenance,_help})
                UIF.Recolor(button,button == tab ? ButtonStyle.Primary : ButtonStyle.Secondary);
            SyncRoom(true);
        }

        private void ChangeLimit(int index)
        {
            if (!IsOpen || !_roomPage.gameObject.activeInHierarchy || !NetworkServer.active ||
                UIRoot.Instance.TopScreen != this) return;
            MaxPlayersCore.SetLimit(index + MaxPlayersCore.MinLimit);
        }

        internal void SyncRoom(bool force = false)
        {
            if (_limit == null || !_roomPage.gameObject.activeSelf) return;
            bool host = NetworkServer.active;
            int count = PlayerNet.All?.Count ?? 0;
            int want = MaxPlayersCore.Limit - MaxPlayersCore.MinLimit;
            if (host && _limit.Index != want) _limit.SetIndex(want);
            if (!force && _host == host && _count == count) return;
            _host = host;
            _count = count;
            _limit.gameObject.SetActive(host);
            _limitLabel.Text = host ? L("房间人数上限","Player limit") :
                count > 0 ? L("仅房主可调节人数","Only the host can change the limit") : L("尚未加入房间","No active room");
            _roomInfo.Text = (count > 0 ? L($"当前机组共 {count} 人。","Crew members: " + count + ". ") : "") +
                (host ? L("上限包括房主。调低上限会限制新成员加入，已加入的玩家会留在房间。", "The limit includes you. Lowering it only affects new arrivals.") :
                L("创建好友房后，房主可在这里或暂停菜单设置 1～8 人。", "Host a friends lobby to set a limit of 1–8 here or in the pause menu."));
        }

        internal void UpdateContent(string version,string headline,string body,bool auto,bool preview,bool enabled,string action)
        {
            _title.Text = L("机组中心","Crew Center");
            _version.Text = "Extended Crew   /   v" + version;
            _room.Label.Text = L("房间设置","Room");
            _maintenance.Label.Text = L("更新与维护","Maintenance");
            _help.Label.Text = L("帮助","Help");
            _close.Label.Text = L("返回","Back");
            _guide.Text = L("从 Steam 启动游戏，创建好友房并邀请好友。按 Esc 可快速调整人数，默认上限为 8 人。\n\n更新和卸载需确认，退出游戏后生效。安装器可删除，Windows 应用列表也能卸载。",
                "Start from Steam, host a friends lobby and invite your crew. Press Esc to adjust the limit (default 8).\n\nUpdates and removal take effect after confirmation and exit. You can delete the installer and uninstall from Windows Settings.");
            _headline.Text = headline;
            _body.Text = body;
            _automatic.Label.Text = auto ? L("启动检查 · 开","Check on launch · On") : L("启动检查 · 关","Check on launch · Off");
            _channel.Label.Text = preview ? L("通道 · 含预览版","Include previews") : L("通道 · 稳定版","Stable only");
            _remove.Label.Text = L("退出后卸载","Uninstall on exit");
            _action.Label.Text = action;
            foreach (var b in new[]{_automatic,_channel,_remove,_action}) b.SetInteractable(enabled);
            SyncRoom(true);
        }
    }
}
