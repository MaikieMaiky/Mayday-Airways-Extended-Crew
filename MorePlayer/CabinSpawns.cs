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
        private readonly float[] _until = new float[CrewRules.Cap];
        private readonly Vector3[] _origin = new Vector3[CrewRules.Cap];
        private readonly int[] _pending = new int[CrewRules.Cap];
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
                _until[i] = _until[_count];
                _origin[i] = _origin[_count];
                _players[_count] = null;
            }

            float now = Time.unscaledTime;
            // First collect the entire reset. Earlier members have priority only if
            // BOTH players are spawning, never over somebody already standing there.
            for (int i = 0; i < all.Count; i++)
            {
                _pending[i] = -1;
                var p = all[i];
                if (p == null) continue;
                int slot = 0;
                while (slot < _count && _players[slot] != p) slot++;
                Vector3 pos = p.transform.position;
                if (slot == _count || _serial[slot] != p.ServerTeleports)
                {
                    if (slot == _count) _players[_count++] = p;
                    _serial[slot] = p.ServerTeleports;
                    _origin[slot] = pos;
                    _until[slot] = all.Count > 4 && AtSpawn(pos) ? now + 1.25f : 0;
                }
                if (_until[slot] == 0) continue;
                Vector3 drift = pos - _origin[slot];
                if (all.Count <= 4 || p.IsDead || p.IsSpectator || p.IsSeated || p.Tethered ||
                    p.IsHauled || drift.x * drift.x + drift.z * drift.z > .01f || !AtSpawn(pos))
                    _until[slot] = 0;
                else if (now > _until[slot])
                {
                    _until[slot] = 0;
                    MaxLog.Warn("No clear aisle position available. Keeping original spawn.");
                }
                else _pending[i] = slot;
            }

            for (int i = 0; i < all.Count; i++)
            {
                int slot = _pending[i];
                if (slot < 0) continue;
                var p = all[i];
                if (Occupied(p, p.transform.position, i, _pending))
                {
                    if (p.connectionToClient == null || !TryPlace(p, i)) continue;
                    _serial[slot] = p.ServerTeleports;
                }
                _until[slot] = 0;
            }
        }

        private static bool AtSpawn(Vector3 pos)
        {
            for (int i = 0; i < 4; i++)
                if ((PlaneLayout.CabinSpawn(i) - pos).sqrMagnitude < 0.09f) return true;
            return false;
        }

        private static bool Occupied(PlayerNet self, Vector3 pos, int index, int[] pending = null)
        {
            var all = PlayerNet.All;
            for (int j = 0; j < all.Count; j++)
            {
                if (pending != null && j > index && pending[j] >= 0) continue;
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
