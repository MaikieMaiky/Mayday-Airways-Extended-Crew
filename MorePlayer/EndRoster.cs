using System;
using System.Collections;
using System.Reflection;
using Mayday;
using Mayday.UI;
using UnityEngine;

namespace MorePlayer
{
    // Build native chips with the same objects consumed by the game's animations and tips.
    // Do not change EndInfo, save data, RPCs, or the original six entries.
    internal sealed class EndRoster
    {
        private object _waiting;
        private float _nextCheck;
        private static class Api
        {
            internal static readonly Type Card = typeof(RunEndCard);
            internal static readonly FieldInfo Data = NativeUi.Field(Card, "data");
            internal static readonly FieldInfo Crew = NativeUi.Field(Data.FieldType, "crew");
            internal static readonly FieldInfo Preview = NativeUi.Field(Data.FieldType, "preview");
            internal static readonly FieldInfo FromEnd = NativeUi.Field(Data.FieldType, "fromEnd");
            internal static readonly FieldInfo Chips = NativeUi.Field(Card, "chips");
            internal static readonly MethodInfo Make = NativeUi.Method(Card, "MakeChip");
            internal static readonly Type Member = Make.GetParameters()[0].ParameterType;
            internal static readonly FieldInfo Id = NativeUi.Field(Member, "id");
            internal static readonly FieldInfo Name = NativeUi.Field(Member, "name");
            internal static readonly FieldInfo Deaths = NativeUi.Field(Member, "deaths");
            internal static readonly FieldInfo Rt = NativeUi.Field(Make.ReturnType, "rt");
        }

        public void Tick()
        {
            if (!RunEndCard.IsCardOpen) { _waiting = null; return; }
            var card = RunEndCard.Instance;
            object data = Api.Data.GetValue(card);
            if (data == null) return;
            var chips = (IList)Api.Chips.GetValue(card);
            if (chips.Count != 6 || (bool)Api.Preview.GetValue(data)) return;
            var crew = (IList)Api.Crew.GetValue(data);
            if (crew.Count < 6 || crew.Count > CrewRules.Cap) return;
            // Native BuildChips truncates to six even when the card already owns
            // all the members. Reuse that snapshot on redraw, without appending twice.
            if (crew.Count > 6)
            {
                Rebuild(card, crew, chips, default, crew.Count);
                return;
            }
            if (ReferenceEquals(_waiting, data) && Time.unscaledTime < _nextCheck) return;
            _waiting = data;
            _nextCheck = Time.unscaledTime + .2f;

            var first = new uint[6];
            for (int i = 0; i < 6; i++) first[i] = (uint)Api.Id.GetValue(crew[i]);
            var end = CrashSeq.End;
            if (!(bool)Api.FromEnd.GetValue(data))
            {
                var players = PlayerNet.All;
                if (players == null || players.Count < 7 || players.Count > 8) return;
                end = new EndInfo { crewIds = new uint[players.Count], crewNames = new string[players.Count],
                                    crewDeaths = new byte[players.Count] };
                for (int i = 0; i < players.Count; i++)
                {
                    var p = players[i];
                    if (p == null) return;
                    end.crewIds[i] = p.netId;
                    end.crewNames[i] = p.DisplayName;
                    end.crewDeaths[i] = p.Deaths;
                }
            }
            if (!CrewRules.MatchingReport(end.crewIds, end.crewNames, end.crewDeaths, first)) return;

            Rebuild(card, crew, chips, end, end.crewIds.Length);
        }

        private static void Rebuild(RunEndCard card, IList crew, IList chips, EndInfo end, int n)
        {
            int originalCount = crew.Count;
            float w = CrewRules.ChipWidth(n);
            var members = new object[n];
            var replacement = new object[n];
            var old = new RectTransform[6];
            for (int i = 0; i < 6; i++) old[i] = (RectTransform)Api.Rt.GetValue(chips[i]);
            try
            {
                for (int i = 0; i < n; i++)
                {
                    object member = i < originalCount ? crew[i] : Activator.CreateInstance(Api.Member);
                    if (i >= originalCount)
                    {
                        Api.Id.SetValue(member, end.crewIds[i]);
                        Api.Name.SetValue(member, end.crewNames[i]);
                        Api.Deaths.SetValue(member, (int)end.crewDeaths[i]);
                    }
                    members[i] = member;
                    replacement[i] = Api.Make.Invoke(card, new object[] { member, i, w, w - 8f, PlayerNet.Local });
                }
                for (int i = originalCount; i < n; i++) crew.Add(members[i]);
                for (int i = 6; i < n; i++) chips.Add(replacement[i]);
                for (int i = 0; i < 6; i++) chips[i] = replacement[i];
            }
            catch
            {
                while (crew.Count > originalCount) crew.RemoveAt(crew.Count - 1);
                while (chips.Count > 6) chips.RemoveAt(chips.Count - 1);
                foreach (var chip in replacement)
                    if (chip != null) Remove((RectTransform)Api.Rt.GetValue(chip));
                throw;
            }
            foreach (var rt in old) Remove(rt);
            MaxLog.Info("End card: " + n + " members.");
        }

        private static void Remove(RectTransform rt)
        {
            if (rt == null) return;
            rt.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(rt.gameObject);
        }
    }
}
