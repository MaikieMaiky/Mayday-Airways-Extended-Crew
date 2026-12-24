using System;
using System.Reflection;
using Mayday;
using Mayday.UI;
using UnityEngine;
using UnityEngine.UI;

namespace MorePlayer
{
    internal static class NativeUi
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static |
                                           BindingFlags.NonPublic | BindingFlags.Public;
        public static FieldInfo Field(Type t, string name) =>
            t.GetField(name, Flags) ?? throw new MissingFieldException(t.FullName, name);
        public static MethodInfo Method(Type t, string name) =>
            t.GetMethod(name, Flags) ?? throw new MissingMethodException(t.FullName, name);
    }

    // Preserve the native strip's reserved 300 px (4 portraits + overflow). A second
    // native strip supplies its own hover target, avatars, death and microphone states.
    internal sealed class CrewStrip
    {
        private static class Api
        {
            internal static readonly Type Strip = typeof(TabPanelCrewStrip);
            internal static readonly Type Header = Strip.Assembly.GetType("Mayday.UI.TabletHeader", true);
            internal static readonly FieldInfo Live = NativeUi.Field(Header, "live");
            internal static readonly FieldInfo Crew = NativeUi.Field(Header, "crew");
            internal static readonly FieldInfo Members = NativeUi.Field(Strip, "members");
            internal static readonly Type Member = Members.FieldType.GetElementType();
            internal static readonly FieldInfo Root = NativeUi.Field(Strip, "root");
            internal static readonly FieldInfo Overlay = NativeUi.Field(Strip, "overlay");
            internal static readonly FieldInfo More = NativeUi.Field(Strip, "moreRt");
            internal static readonly FieldInfo Rt = NativeUi.Field(Member, "rt");
            internal static readonly FieldInfo Avatar = NativeUi.Field(Member, "avatar");
            internal static readonly FieldInfo Player = NativeUi.Field(Member, "player");
            internal static readonly FieldInfo Underline = NativeUi.Field(Member, "underline");
            internal static readonly MethodInfo Layout = NativeUi.Method(Strip, "Layout");
            internal static readonly MethodInfo Status = NativeUi.Method(Strip, "StatusOf");
            internal static readonly MethodInfo Apply = NativeUi.Method(Strip, "ApplyStatus");
            internal static readonly MethodInfo Voice = NativeUi.Method(Strip, "TickVoice");
            internal static readonly MethodInfo Hover = NativeUi.Method(Strip, "TickHover");
        }

        private TabPanelCrewStrip _main, _extra;
        private RectTransform _container, _root, _more;
        private readonly RectTransform[] _original = new RectTransform[4];
        private readonly object[] _members = new object[4];
        private readonly CrewAvatar[] _avatars = new CrewAvatar[4];
        private readonly Image[] _lines = new Image[4];
        private readonly PlayerNet[] _last = new PlayerNet[4];
        private int _shown;
        private float _next;

        public void Tick()
        {
            var all = PlayerNet.All;
            int count = 0;
            if (all != null)
                for (int i = 0; i < all.Count; i++) if (all[i] != null) count++;
            if (count <= 4 || count > CrewRules.Cap)
            {
                if (_shown != 0) Restore();
                return;
            }
            var header = Api.Live.GetValue(null) as MonoBehaviour;
            if (header == null || !header.isActiveAndEnabled) return;
            var main = Api.Crew.GetValue(header) as TabPanelCrewStrip;
            if (main == null || !main.isActiveAndEnabled || main.ShownSlots != 5) return;

            if (_main != main || _extra == null)
            {
                Restore();
                Build(main);
            }

            if (_shown != count)
            {
                float scale = CrewRules.StripScale(count);
                Api.Layout.Invoke(_extra, new object[] { count - 4, 0 });
                _container.localScale = _extra.transform.localScale = Vector3.one * scale;
                _container.gameObject.SetActive(true);
                _extra.gameObject.SetActive(true);
                for (int i = 0; i < 4; i++) _original[i].SetParent(_container, false);
                _shown = count;
                _next = 0;
            }
            if (_more.gameObject.activeSelf) _more.gameObject.SetActive(false);
            float now = Time.unscaledTime;
            if (now < _next) return;
            _next = now + 0.04f;
            int ordinal = 0;
            for (int i = 0; i < all.Count; i++)
            {
                PlayerNet p = all[i];
                if (p == null || ordinal++ < 4) continue;
                int k = ordinal - 5;
                object member = _members[k];
                if (_last[k] != p)
                {
                    Api.Player.SetValue(member, p);
                    _last[k] = p;
                }
                _lines[k].enabled = p == PlayerNet.Local;
                _avatars[k].Tick(p);
                var status = Api.Status.Invoke(null, new object[] { p });
                Api.Apply.Invoke(_extra, new[] { member, status });
                Api.Voice.Invoke(_extra, new object[] { member, p, 0.04f });
            }
            for (int i = count - 4; i < 4; i++) _last[i] = null;
            Api.Hover.Invoke(_extra, new object[] { 0.04f });
        }

        private void Build(TabPanelCrewStrip main)
        {
            _main = main;
            _root = (RectTransform)Api.Root.GetValue(main);
            _more = (RectTransform)Api.More.GetValue(main);
            var overlay = (RectTransform)Api.Overlay.GetValue(main);
            _container = UIF.Rect("ExtendedCrewFront", _root);
            _container.pivot = _container.anchorMin = _container.anchorMax = new Vector2(0, .5f);
            _container.anchoredPosition = Vector2.zero;
            _container.sizeDelta = new Vector2(238, 52);
            _extra = TabPanelCrewStrip.Create(_root, overlay, new Vector2(300, -26));
            var front = (Array)Api.Members.GetValue(main);
            var back = (Array)Api.Members.GetValue(_extra);
            for (int i = 0; i < 4; i++)
            {
                _original[i] = (RectTransform)Api.Rt.GetValue(front.GetValue(i));
                object m = _members[i] = back.GetValue(i);
                _avatars[i] = (CrewAvatar)Api.Avatar.GetValue(m);
                _lines[i] = (Image)Api.Underline.GetValue(m);
                _last[i] = null;
            }
        }

        public void Restore()
        {
            if (_root != null)
            {
                foreach (var rt in _original)
                    if (rt != null && rt.parent == _container) rt.SetParent(_root, false);
                if (_more != null) _more.gameObject.SetActive(_main != null && _main.ShownSlots == 5);
            }
            if (_extra != null) _extra.gameObject.SetActive(false);
            if (_container != null) _container.gameObject.SetActive(false);
            _shown = 0;
            for (int i = 0; i < 4; i++) _last[i] = null;
        }
    }
}
