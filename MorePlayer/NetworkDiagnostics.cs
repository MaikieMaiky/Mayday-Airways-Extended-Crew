using System;
using Mayday;
using Mirror;
using Steamworks;
using UnityEngine;

namespace MorePlayer
{
    /// <summary>
    /// Emits a low-frequency, privacy-safe snapshot that makes real multiplayer
    /// reports actionable without recording Steam IDs, names or lobby secrets.
    /// </summary>
    internal static class NetworkDiagnostics
    {
        private const float Interval = 0.5f;
        private static float _next;
        private static string _last;

        public static void Tick()
        {
            float now = Time.unscaledTime;
            if (now < _next) return;
            _next = now + Interval;

            bool server = NetworkServer.active;
            bool client = NetworkClient.active;
            string role = server ? (client ? "host" : "server") : client ? "client" : "offline";
            int players = CountPlayers();
            int managerLimit = NetworkManager.singleton == null ? -1 : NetworkManager.singleton.maxConnections;
            int seats = -1;
            int members = -1;

            if (server)
            {
                try
                {
                    Mayday.Net.NetSession session = Mayday.Net.NetSession.Instance;
                    if (session != null && session.InSession && session.IsHost && session.CurrentLobby != 0)
                    {
                        var lobby = new CSteamID(session.CurrentLobby);
                        if (lobby.IsValid())
                        {
                            seats = SteamMatchmaking.GetLobbyMemberLimit(lobby);
                            members = SteamMatchmaking.GetNumLobbyMembers(lobby);
                        }
                    }
                }
                catch (Exception e)
                {
                    MaxLog.Warn("network diagnostics lobby read failed: " + e.Message);
                }
            }

            string line = $"NET role={role} players={players} limit={MaxPlayersCore.Limit} " +
                          $"mirror={managerLimit} lobbyMembers={members} lobbySeats={seats}";
            if (line == _last) return;
            _last = line;
            MaxLog.Info(line);
        }

        public static void Reset()
        {
            _next = 0f;
            _last = null;
        }

        private static int CountPlayers()
        {
            try
            {
                var all = PlayerNet.All;
                if (all == null) return 0;
                int count = 0;
                for (int i = 0; i < all.Count; i++) if (all[i] != null) count++;
                return count;
            }
            catch (Exception e)
            {
                MaxLog.Warn("network diagnostics player read failed: " + e.Message);
                return -1;
            }
        }
    }
}
