// Modified for Extended Crew 0.1.0 (8-player fork of MorePlayer v1.0.10).
using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using Mirror;
using Steamworks;
using UnityEngine;

namespace MorePlayer
{
    /// <summary>
    /// Room player cap state plus the enforcement that actually lifts the vanilla limit.
    ///
    /// The full (Mono) build has no Harmony (BepInEx's own preloader throws MissingMethodException
    /// on this runtime), so every value is re-applied by polling instead of patching. The vanilla
    /// build has four independent capacity gates:
    ///   * Mirror.NetworkManager.maxConnections  -- hardcoded to 4 by MaydayNetworkManager.ApplyDefaults;
    ///   * the static Mirror.NetworkServer.maxConnections -- copied from the manager in Listen() and
    ///     read by IsConnectionAllowed(), so it stays at 4 even after the manager field is fixed;
    ///   * the live FizzySteamworks server -- copies the manager limit at ServerStart() and can
    ///     reject incoming Steam connections before Mirror sees them;
    ///   * the Steam lobby member limit -- SteamLobbyService.Create passes a hardcoded 4 to
    ///     CreateLobby and never revises it, so a >4 room is created too small.
    /// </summary>
    internal static class MaxPlayersCore
    {
        public const int MinLimit = 1;
        public const int MaxLimit = CrewRules.Cap;
        public const int DefaultLimit = MaxLimit;

        private const string Key = "maxPlayers";
        private const string FizzyType = "Mirror.FizzySteam.FizzySteamworks";
        private const BindingFlags StaticFields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        private const BindingFlags InstanceFields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private const float LobbyCheckInterval = 1f;
        private const float LobbyInitialRetry = 2f;
        private const float LobbyMaxRetry = 30f;

        private static readonly string ConfigPath = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "ExtendedCrew.cfg");

        private static FieldInfo _serverMaxConnections;
        private static FieldInfo _fizzyServer;
        private static FieldInfo _fizzyMaxConnections;
        private static Type _fizzyServerType;
        private static string _capacityWarning;
        private static ulong _lobbyId;
        private static int _lobbyTarget;
        private static float _nextLobbyCheck;
        private static float _nextLobbyWrite;
        private static float _lobbyRetryDelay = LobbyInitialRetry;
        private static bool _lobbyConfirmed;

        /// <summary>Room player cap. Default 8, adjustable 1..8, persisted to ExtendedCrew.cfg.</summary>
        public static int Limit { get; private set; } = DefaultLimit;

        public static void Load()
        {
            int v = DefaultLimit;
            try
            {
                if (File.Exists(ConfigPath))
                {
                    foreach (string raw in File.ReadAllLines(ConfigPath))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;

                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;

                        string key = line.Substring(0, eq).Trim();
                        string val = line.Substring(eq + 1).Trim();
                        if (string.Equals(key, Key, StringComparison.OrdinalIgnoreCase) &&
                            int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                            v = parsed;
                    }
                }
            }
            catch (Exception e)
            {
                MaxLog.Warn("config read failed: " + e.Message);
            }

            Limit = Clamp(v);
            if (!File.Exists(ConfigPath)) Save(); // Never rewrite an existing file just by starting the game.
            MaxLog.Info($"config loaded: {Key}={Limit}");
        }

        /// <summary>Clamp, persist and (via the poll) apply a new cap. Shared by the in-game selector.</summary>
        public static void SetLimit(int v)
        {
            v = Clamp(v);
            if (v == Limit) return;

            Limit = v;
            MaxLog.Info($"[MaxPlayers] limit -> {v}");
            if (NetworkServer.active) Apply();
            Save();
        }

        private static int Clamp(int v) => CrewRules.Clamp(v);

        private static void Save()
        {
            try
            {
                File.WriteAllText(ConfigPath,
                    "# Mayday Airways room player cap (1-" + MaxLimit + "). Edit while the game is closed.\n" +
                    Key + "=" + Limit + "\n");
            }
            catch (Exception e)
            {
                MaxLog.Warn("config write failed: " + e.Message);
            }
        }

        /// <summary>Push the current limit onto every live layer that gates a join.</summary>
        public static void Apply()
        {
            if (!NetworkServer.active)
            {
                if (_lobbyId != 0) ResetLobbySync(0);
                _capacityWarning = null;
                return;
            }

            try
            {
                ApplyManager();
                ApplyServerStatic();
                ApplyFizzyServer();
                _capacityWarning = null;
            }
            catch (Exception e)
            {
                if (_capacityWarning != e.Message)
                {
                    _capacityWarning = e.Message;
                    MaxLog.Warn("host capacity sync failed; not publishing Steam seats: " + e.Message);
                }
                return;
            }

            ApplyLobbySeats();
        }

        private static void ApplyManager()
        {
            NetworkManager nm = NetworkManager.singleton;
            if (nm == null) throw new InvalidOperationException("No active NetworkManager.");
            if (nm.maxConnections == Limit) return;

            int old = nm.maxConnections;
            nm.maxConnections = Limit;
            MaxLog.Info($"[MaxPlayers] NetworkManager.maxConnections {old} -> {Limit}");
        }

        /// <summary>
        /// Mirror copies NetworkManager.maxConnections into the static NetworkServer.maxConnections at
        /// Listen() time and IsConnectionAllowed() reads that copy, so a join is refused after the
        /// original 4 even once the manager field is fixed. Re-write the static copy directly.
        /// </summary>
        private static void ApplyServerStatic()
        {
            if (_serverMaxConnections == null)
                _serverMaxConnections = typeof(NetworkServer).GetField(
                    "maxConnections", StaticFields);
            if (_serverMaxConnections == null || _serverMaxConnections.FieldType != typeof(int))
                throw new MissingFieldException("NetworkServer.maxConnections");

            int cur = (int)_serverMaxConnections.GetValue(null);
            if (cur == Limit) return;

            _serverMaxConnections.SetValue(null, Limit);
            MaxLog.Info($"[MaxPlayers] NetworkServer.maxConnections {cur} -> {Limit}");
        }

        private static void ApplyFizzyServer()
        {
            Transport transport = Transport.active;
            if (transport == null) throw new InvalidOperationException("No active host transport.");
            Type transportType = transport.GetType();
            if (transportType.FullName != FizzyType) return;

            if (_fizzyServer == null) _fizzyServer = transportType.GetField("server", StaticFields);
            if (_fizzyServer == null) throw new MissingFieldException("FizzySteamworks.server");
            object server = _fizzyServer.GetValue(null);
            if (server == null) throw new InvalidOperationException("FizzySteamworks server is not running.");

            Type serverType = server.GetType();
            if (_fizzyServerType != serverType)
            {
                _fizzyMaxConnections = serverType.GetField("maxConnections", InstanceFields);
                _fizzyServerType = serverType;
            }
            if (_fizzyMaxConnections == null || _fizzyMaxConnections.FieldType != typeof(int))
                throw new MissingFieldException(serverType.FullName, "maxConnections");

            int cur = (int)_fizzyMaxConnections.GetValue(server);
            if (cur == Limit) return;
            _fizzyMaxConnections.SetValue(server, Limit);
            MaxLog.Info($"[MaxPlayers] Fizzy {serverType.Name}.maxConnections {cur} -> {Limit}");
        }

        private static void ApplyLobbySeats()
        {
            Mayday.Net.NetSession session = Mayday.Net.NetSession.Instance;
            if (session == null || !session.InSession || !session.IsHost) return;

            ulong id = session.CurrentLobby;
            if (_lobbyId != id || _lobbyTarget != Limit) ResetLobbySync(id);
            if (id == 0) return;
            var lobby = new CSteamID(id);
            if (!lobby.IsValid()) return;

            float now = Time.unscaledTime;
            if (now < _nextLobbyCheck) return;
            _nextLobbyCheck = now + LobbyCheckInterval;

            try
            {
                int cur = SteamMatchmaking.GetLobbyMemberLimit(lobby);
                if (cur == Limit)
                {
                    if (!_lobbyConfirmed) MaxLog.Info($"[MaxPlayers] Steam lobby seats confirmed: {cur}");
                    _lobbyConfirmed = true;
                    _lobbyRetryDelay = LobbyInitialRetry;
                    _nextLobbyWrite = 0f;
                    return;
                }

                _lobbyConfirmed = false;
                if (now < _nextLobbyWrite) return;
                if (SteamMatchmaking.GetLobbyOwner(lobby) != SteamUser.GetSteamID())
                {
                    MaxLog.Warn("Steam lobby seats not updated: local player is not the lobby owner.");
                    BackOffLobby(now);
                    return;
                }

                // Keep existing members when lowering the cap. Mirror blocks new connections now;
                // Steam can be updated once enough members leave.
                if (cur > Limit && SteamMatchmaking.GetNumLobbyMembers(lobby) > Limit) return;

                bool accepted = SteamMatchmaking.SetLobbyMemberLimit(lobby, Limit);
                if (accepted) MaxLog.Info($"[MaxPlayers] Steam lobby seats requested: {cur} -> {Limit}");
                else MaxLog.Warn($"Steam rejected lobby seats {cur} -> {Limit}; retry in {_lobbyRetryDelay}s.");
                BackOffLobby(now);
            }
            catch (Exception e)
            {
                MaxLog.Warn("Steam lobby seat sync failed: " + e.Message);
                BackOffLobby(now);
                _nextLobbyCheck = _nextLobbyWrite;
            }
        }

        private static void ResetLobbySync(ulong id)
        {
            _lobbyId = id;
            _lobbyTarget = Limit;
            _nextLobbyCheck = 0f;
            _nextLobbyWrite = 0f;
            _lobbyRetryDelay = LobbyInitialRetry;
            _lobbyConfirmed = false;
        }

        private static void BackOffLobby(float now)
        {
            _nextLobbyWrite = now + _lobbyRetryDelay;
            _lobbyRetryDelay = Math.Min(_lobbyRetryDelay * 2f, LobbyMaxRetry);
        }
    }
}
