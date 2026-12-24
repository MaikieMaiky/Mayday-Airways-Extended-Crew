using Mayday;
using Mirror;
using UnityEngine;

namespace MorePlayer
{
    // The server already replicates ServerTeleport to vanilla clients. Correct a duplicate
    // only during a new spawn or a native cabin reset, never during ordinary movement.
    internal sealed class CabinSpawns
    {
        private readonly PlayerNet[] _players = new PlayerNet[CrewRules.Cap];
        private readonly int[] _serial = new int[CrewRules.Cap];
        private int _count;

        public void Tick()
        {
            var all = PlayerNet.All;
            if (!NetworkServer.active || all == null || all.Count > CrewRules.Cap)
            {
                while (_count > 0) _players[--_count] = null;
                return;
            }

            for (int i = _count - 1; i >= 0; i--)
            {
                if (_players[i] != null && all.Contains(_players[i])) continue;
                _players[i] = _players[--_count];
                _serial[i] = _serial[_count];
                _players[_count] = null;
            }

            for (int i = 0; i < all.Count; i++)
            {
                var p = all[i];
                if (p == null) continue;
                int slot = 0;
                while (slot < _count && _players[slot] != p) slot++;
                if (slot == _count) _players[_count++] = p;
                else if (_serial[slot] == p.ServerTeleports) continue;
                _serial[slot] = p.ServerTeleports;

                if (all.Count <= 4 || p.IsDead || p.IsSpectator || p.IsSeated ||
                    p.Tethered || p.IsHauled || p.connectionToClient == null) continue;
                Vector3 pos = p.transform.position;
                if (!AtSpawn(pos) || !Occupied(p, pos, i)) continue;
                if (TryPlace(p, i)) _serial[slot] = p.ServerTeleports;
                else MaxLog.Warn("No clear aisle position available. Keeping original spawn.");
            }
        }

        private static bool AtSpawn(Vector3 pos)
        {
            for (int i = 0; i < 4; i++)
                if ((PlaneLayout.CabinSpawn(i) - pos).sqrMagnitude < 0.09f) return true;
            return false;
        }

        private static bool Occupied(PlayerNet self, Vector3 pos, int before)
        {
            var all = PlayerNet.All;
            for (int j = 0; j < before; j++)
            {
                var other = all[j];
                if (other == null || other == self || other.IsDead || other.IsSpectator) continue;
                Vector3 delta = other.transform.position - pos;
                if (Mathf.Abs(delta.y) < 1.5f && delta.x * delta.x + delta.z * delta.z < 0.72f * 0.72f)
                    return true;
            }
            return false;
        }

        private static bool TryPlace(PlayerNet p, int i)
        {
            if (!TryFind(p, i, out Vector3 target)) return false;
            p.ServerTeleport(target, 0f);
            MaxLog.Info($"Cabin spawn corrected for netId={p.netId}.");
            return true;
        }

        private static bool TryFind(PlayerNet p, int i, out Vector3 target)
        {
            target = Vector3.zero;
            var cc = p.GetComponent<CharacterController>();
            if (cc == null) return false;
            float radius = cc.radius;
            float half = Mathf.Max(0f, cc.height * 0.5f - radius);
            for (int attempt = 0; attempt < 6; attempt++)
            {
                int k = CrewRules.Candidate(Mathf.Max(0, i - 4), attempt);
                var pos = PlaneLayout.CabinSpawn((k + 1) % 2);
                pos.z = PlaneLayout.CabinSpawn(0).z + CrewRules.AisleOffset(k);
                if (pos.z + radius >= PlaneLayout.CabinZMax ||
                    Mathf.Abs(pos.x) + radius >= PlaneLayout.AisleHalfWidth ||
                    Occupied(p, pos, PlayerNet.All.Count)) continue;
                Vector3 center = pos + cc.center;
                Vector3 up = Vector3.up * half;
                if (Physics.CheckCapsule(center - up, center + up, radius * 0.95f,
                    -1, QueryTriggerInteraction.Ignore)) continue;
                if (!Physics.Raycast(center, Vector3.down, half + radius + 0.55f,
                    -1, QueryTriggerInteraction.Ignore)) continue;
                target = pos;
                return true;
            }
            return false;
        }
    }
}
