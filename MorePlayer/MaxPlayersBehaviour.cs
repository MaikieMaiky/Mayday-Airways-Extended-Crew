// Modified for Extended Crew 0.1.0 (8-player fork of MorePlayer v1.0.10).
using System;
using System.Reflection;
using Mayday;
using Mayday.UI;
using TMPro;
using UnityEngine;

namespace MorePlayer
{
    /// <summary>
    /// Drives the whole mod: a throttled poll that (a) re-applies the configured cap onto every live
    /// join gate and (b) injects the host-only "房间人数上限" selector into the in-game pause menu,
    /// mirroring the Play screen control. The full build has no Harmony, so nothing here is a patch --
    /// the value is simply rewritten faster than the vanilla code can reset it.
    /// </summary>
    public sealed class MaxPlayersBehaviour : MonoBehaviour
    {
        private const string RowName = "MaydayPauseMaxPlayersRow";
        private const string LabelName = "MaydayPauseMaxPlayersLabel";
        private const string SelName = "MaydayPauseMaxPlayersSel";

        // Only network cap reconciliation is throttled; menu visibility follows the current role.
        private const float PollInterval = 0.15f;

        // UIRoot.pause and PauseScreen.inviteBtn are not public in the shipping assembly, so they are
        // read through cached reflection handles instead of direct field access.
        private static FieldInfo _pauseField;
        private static FieldInfo _inviteField;

        private readonly CrewListLayout _crewLayout = new CrewListLayout();
        private PauseScreen _selectorPause;
        private GameObject _row;
        private UIText _label;
        private UISelector _sel;
        private float _nextPoll;
        private bool _loggedError;
        private bool _loggedCrewError;
        private readonly CabinSpawns _spawns = new CabinSpawns();
        private readonly CrewStrip _strip = new CrewStrip();
        private readonly EndRoster _report = new EndRoster();
        private bool _spawnFailed, _stripFailed, _reportFailed;

        private static void Failed(ref bool disabled, string feature, Exception e)
        {
            disabled = true;
            MaxLog.Warn(feature + " disabled for this launch: " + e);
        }

        private void OnEnable()
        {
            Loc.OnLanguageChanged += RefreshLabel;
            RefreshLabel();
        }

        private void OnDisable() => Loc.OnLanguageChanged -= RefreshLabel;

        private static string PlayerLimitLabel =>
            Loc.Lang == "schinese" ? "房间人数上限" : "Player Limit";

        private void RefreshLabel()
        {
            if (_label != null) _label.Text = PlayerLimitLabel;
        }

        private void Update()
        {
            if (!_spawnFailed)
            {
                try { _spawns.Tick(); }
                catch (Exception e) { Failed(ref _spawnFailed, "cabin spawn", e); }
            }
            try { Tick(); }
            catch (Exception e)
            {
                if (!_loggedError) { _loggedError = true; MaxLog.Warn("behaviour: " + e.Message); }
            }
        }

        private void LateUpdate()
        {
            if (!_stripFailed)
            {
                try { _strip.Tick(); }
                catch (Exception e) { Failed(ref _stripFailed, "tablet", e); _strip.Restore(); }
            }
            if (!_reportFailed)
            {
                try { _report.Tick(); }
                catch (Exception e) { Failed(ref _reportFailed, "end card", e); }
            }
            try
            {
                UIRoot root = UIRoot.Instance;
                PauseScreen pause = root == null ? null : GetPause(root);
                RefreshSelector(pause);
                if (pause != null && pause.IsOpen) _crewLayout.Refresh(pause);
            }
            catch (Exception e)
            {
                if (!_loggedCrewError)
                {
                    _loggedCrewError = true;
                    MaxLog.Warn("pause menu: " + e);
                }
            }
        }

        private void Tick()
        {
            float now = Time.unscaledTime;
            if (now < _nextPoll) return;
            _nextPoll = now + PollInterval;

            // Enforce the cap on every layer the vanilla build would otherwise clamp back to 4.
            MaxPlayersCore.Apply();
            NetworkDiagnostics.Tick();
        }

        private void RefreshSelector(PauseScreen pause)
        {
            if (pause != null && _selectorPause != pause)
            {
                if (_row != null)
                {
                    _row.SetActive(false);
                    Destroy(_row);
                }
                _row = null;
                _label = null;
                _sel = null;
                _selectorPause = pause;
            }

            // PauseScreen can survive a host -> guest transition; hide the entire layout slot.
            if (!Mirror.NetworkServer.active || pause == null || !pause.IsOpen)
            {
                if (_row != null && _row.activeSelf) _row.SetActive(false);
                return;
            }

            if (_row == null)
            {
                _sel = null;
                Build(pause);
            }
            if (_sel == null) return;
            if (!_row.activeSelf) _row.SetActive(true);

            // keep the selector in sync if the value was changed elsewhere (e.g. the config file)
            int want = ClampIndex(MaxPlayersCore.Limit - MaxPlayersCore.MinLimit);
            if (_sel.Index != want) _sel.SetIndex(want);
        }

        private void Build(PauseScreen pause)
        {
            UIButton invite = GetInvite(pause);
            if (invite == null) return;

            Transform colT = invite.transform.parent;
            if (colT == null) return;
            if (colT.Find(RowName) != null) return; // already built

            // borrow the invite button's slot height so the row blends into the column
            float h = 56f;
            RectTransform inviteRt = invite.GetComponent<RectTransform>();
            if (inviteRt != null && inviteRt.sizeDelta.y > 20f)
                h = Mathf.Clamp(inviteRt.sizeDelta.y * 0.75f, 40f, 72f);

            RectTransform rowRt = UIF.Row(colT, RowName, h, 8f, UIF.Pad(0));
            if (rowRt == null)
            {
                MaxLog.Warn("UIF.Row returned null for pause row");
                return;
            }
            _row = rowRt.gameObject;

            // slot it right under the room-name row (MaydayKick) if present, else under the invite button
            int idx = invite.transform.GetSiblingIndex() + 1;
            Transform room = colT.Find("MaydayRoomRow");
            if (room != null) idx = room.GetSiblingIndex() + 1;
            rowRt.SetSiblingIndex(idx);

            _label = UIF.Text(rowRt, LabelName, PlayerLimitLabel, UITheme.SizeBody, UITheme.Ink,
                TextAlignmentOptions.Left, false, false);

            int count = MaxPlayersCore.MaxLimit - MaxPlayersCore.MinLimit + 1;
            var opts = new string[count];
            for (int i = 0; i < count; i++) opts[i] = (MaxPlayersCore.MinLimit + i).ToString();

            int i0 = ClampIndex(MaxPlayersCore.Limit - MaxPlayersCore.MinLimit);
            _sel = UIF.Selector(rowRt, SelName, opts, i0, OnChanged, 180f);
            // Do not loop: stopping at the ends keeps the 8 -> 1 wrap from ever happening.
            if (_sel != null) _sel.wrap = false;

            MaxLog.Info($"pause ui built under '{colT.name}' h={h} sel={_sel != null}");
        }

        internal static PauseScreen GetPause(UIRoot root)
        {
            // Reading the backing field avoids constructing the screen before the game needs it.
            if (_pauseField == null)
                _pauseField = typeof(UIRoot).GetField(
                    "pause", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return _pauseField == null ? null : _pauseField.GetValue(root) as PauseScreen;
        }

        private static UIButton GetInvite(PauseScreen pause)
        {
            if (_inviteField == null)
                _inviteField = typeof(PauseScreen).GetField(
                    "inviteBtn", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return _inviteField == null ? null : _inviteField.GetValue(pause) as UIButton;
        }

        private static int ClampIndex(int i)
        {
            int max = MaxPlayersCore.MaxLimit - MaxPlayersCore.MinLimit;
            if (i < 0) return 0;
            if (i > max) return max;
            return i;
        }

        private void OnChanged(int index)
        {
            if (!Mirror.NetworkServer.active || _selectorPause == null || !_selectorPause.IsOpen ||
                _row == null || !_row.activeInHierarchy) return;
            MaxPlayersCore.SetLimit(MaxPlayersCore.MinLimit + index);
        }
    }
}
