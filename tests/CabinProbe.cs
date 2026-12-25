using System;
using System.IO;
using System.Reflection;
using Mayday;
using Mayday.Airport;
using Mayday.Net;
using Mayday.UI;
using Mayday.Save;
using Mirror;
using UnityEngine;

namespace Doorstop
{
    // Only the server and its local player run. No sockets or additional Steam identities.
    public sealed class CabinProbe : MonoBehaviour
    {
        private sealed class Peer : NetworkConnectionToClient
        {
            public int Sent;
            public Peer(int id) : base(id, "loopback") { }
            protected override void SendToTransport(ArraySegment<byte> segment, int channelId) => Sent++;
            public override void Disconnect() { }
        }

        private const BindingFlags Flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private int step = -3;
        private static T Field<T>(object o, string name) => (T)o.GetType().GetField(name,Flags).GetValue(o);
        private static MorePlayer.UpdatePanel Updates => UnityEngine.Object.FindFirstObjectByType<MorePlayer.UpdatePanel>();
        private void Capture(string name) => StartCoroutine(CaptureFrame(name));
        private System.Collections.IEnumerator CaptureFrame(string name)
        {
            yield return new WaitForEndOfFrame();
            var target = RenderTexture.GetTemporary(Screen.width,Screen.height,24,RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            var frame = new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
            var layer = name == "maintenance" || name == "room" ? UIRoot.Instance.PopupLayer : UIRoot.Instance.ScreenLayer;
            var canvas = layer.GetComponentInParent<Canvas>().rootCanvas;
            var mode = canvas.renderMode;
            var oldCamera = canvas.worldCamera;
            var camera = new GameObject("Offline UI capture").AddComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.09f,.18f,.26f);
            camera.cullingMask = 1 << layer.gameObject.layer;
            camera.targetTexture = target;
            try
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active = target;
                frame.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);
                frame.Apply();
                File.WriteAllBytes(Path.Combine(Application.dataPath,name+".jpg"),frame.EncodeToJPG(91));
            }
            finally
            {
                canvas.worldCamera = oldCamera;
                canvas.renderMode = mode;
                camera.targetTexture = null;
                Destroy(camera.gameObject);
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Destroy(frame);
            }
        }

        private static Rect Bounds(RectTransform rt)
        {
            Vector3[] corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            return Rect.MinMaxRect(corners[0].x,corners[0].y,corners[2].x,corners[2].y);
        }

        private static void CheckEntry(string field, RectTransform neighbor)
        {
            var button = Field<UIButton>(Updates,field);
            var box = Bounds((RectTransform)button.transform);
            Log($"{field} {box} neighbor {Bounds(neighbor)} at {Screen.width}x{Screen.height}");
            Require(!box.Overlaps(Bounds(neighbor)) && box.xMin >= 0 && box.xMax <= Screen.width &&
                box.yMin >= 0 && box.yMax <= Screen.height && box.height > 10, "entry bounds");
            var events = UnityEngine.EventSystems.EventSystem.current;
            var hits = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
            events.RaycastAll(new UnityEngine.EventSystems.PointerEventData(events){position=box.center}, hits);
            Require(hits.Count > 0 && hits[0].gameObject.GetComponentInParent<UIButton>() == button, "entry hit test " + field);
        }
        private float next = 9;
        private static void Log(string text) => File.AppendAllText("probe.log", text + Environment.NewLine);
        private static void Require(bool ok, string text)
        {
            if (!ok) throw new Exception(text);
        }

        private static void Isolate()
        {
            Require(!NetworkServer.active && !NetworkClient.active, "Session already running");
            var root = Directory.GetCurrentDirectory();
            Require(File.Exists(Path.Combine(root, "ExtendedCrew.test-only")) &&
                Path.GetFullPath(Application.dataPath) == Path.Combine(root, "MaydayAirways_Data"), "Test copy only");
            Achievements.Impl = null;
            var saves = typeof(SaveStore);
            var store = (SaveStore)saves.GetField("instance", Flags).GetValue(null);
            string folder = Path.Combine(root, "TestSaves");
            saves.GetField("dataRoot", Flags).SetValue(store, folder);
            saves.GetField("folderCache", Flags).SetValue(store, null);
            var cache = (Array)saves.GetField("cacheValid", Flags).GetValue(store);
            Array.Clear(cache, 0, cache.Length);
            Require(store.Folder.StartsWith(folder + Path.DirectorySeparatorChar), "Save isolation");
        }

        private void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + .45f;
            try { Check(); }
            catch (Exception ex) { Log("FAIL " + step + " " + ex); enabled = false; Application.Quit(); }
        }

        private static PlayerNet Join(int id)
        {
            var peer = new Peer(id);
            Require(NetworkServer.AddConnection(peer), "add");
            peer.isAuthenticated = true;
            MaydayNetworkManager.Instance.OnServerAddPlayer(peer);
            var p = peer.identity.GetComponent<PlayerNet>();
            p.DisplayName = "Test " + id;
            return p;
        }

        private static readonly Type Core = typeof(MorePlayer.MaxPlayersBehaviour).Assembly.GetType("MorePlayer.MaxPlayersCore");
        private static void Limit(int value) => Core.GetMethod("SetLimit", Flags).Invoke(null, new object[] { value });
        private static PlayerNet At(int i) => PlayerNet.All[i];
        private static void Return() => typeof(GameDirector).GetMethod("CrewToCabin", Flags).Invoke(GameDirector.Instance, null);
        private static void Leave(int id) => typeof(NetworkServer).GetMethod("OnTransportDisconnected", Flags).Invoke(null, new object[] { id });

        private static void Verify(int count, int limit = 8)
        {
            Require(NetworkServer.connections.Count == count && PlayerNet.All.Count == count, "population");
            Require(NetworkManager.singleton.maxConnections == limit &&
                (int)typeof(NetworkServer).GetField("maxConnections", Flags).GetValue(null) == limit, "capacity");
            for (int i = 0; i < count; i++)
            {
                var p = At(i);
                Require(!p.IsDead && !p.IsSpectator && p.connectionToClient.identity == p.netIdentity, "ownership");
                if (i > 0) Require(((Peer)p.connectionToClient).Sent > 0, "no server messages");
                var cc = p.GetComponent<CharacterController>();
                Require(Physics.Raycast(p.transform.position + Vector3.up * .25f, Vector3.down, .8f, -1,
                    QueryTriggerInteraction.Ignore), "missing floor " + i);
                for (int j = 0; j < i; j++)
                {
                    var delta = At(j).transform.position - p.transform.position;
                    delta.y = 0;
                    Require(delta.magnitude >= cc.radius + At(j).GetComponent<CharacterController>().radius,
                        $"overlap {i}/{j} at {p.transform.position}");
                }
            }
        }

        private static void Report()
        {
            var method = typeof(GameDirector).GetMethod("BuildEndInfo", Flags);
            var result = (EndInfo)method.Invoke(GameDirector.Instance, new object[] {
                GameState.Instance, Activator.CreateInstance(method.GetParameters()[1].ParameterType), "" });
            var writer = new NetworkWriter();
            writer.Write(result);
            var reader = new NetworkReader(writer.ToArraySegment());
            var copy = reader.Read<EndInfo>();
            int n = PlayerNet.All.Count;
            Require(copy.crewIds.Length == n && copy.crewNames.Length == n && copy.crewDeaths.Length == n, "report length");
            for (int i = 0; i < n; i++)
                Require(copy.crewIds[i] == At(i).netId && copy.crewNames[i] == (At(i).DisplayName ?? "") &&
                        copy.crewDeaths[i] == At(i).Deaths, "report contents");
        }

        private static void Resources()
        {
            var seat = UnityEngine.Object.FindFirstObjectByType<Mayday.Flight.PilotSeat>();
            Require(seat != null && At(7).ServerSit(seat), "pilot seat");
            Require(!At(6).ServerSit(seat) && PlayerNet.OccupantOf(seat) == At(7), "seat contention");
            At(7).ServerReleaseSeat();
            Require(At(6).ServerSit(seat), "seat reuse");
            At(6).ServerReleaseSeat();
            Log("PASS seat ownership");
            foreach (var item in UnityEngine.Object.FindObjectsByType<Item>(FindObjectsSortMode.None))
            {
                if (!item.IsFree || !At(7).Inventory.ServerPickUpByE(item)) continue;
                Require(!At(6).Inventory.ServerPickUpByE(item), "double pick");
                At(7).Inventory.ServerDropAll();
                Require(item.IsFree && At(6).Inventory.ServerPickUpByE(item), "item handover");
                At(6).Inventory.ServerDropAll();
                Log("PASS item ownership");
                return;
            }
            throw new Exception("No free item");
        }

        private GameObject blocker;
        private int serial;
        private void Check()
        {
            if (step == -3)
            {
                var top = UIRoot.Instance.TopScreen;
                if (top is DiscordInviteScreen) top.CloseInstant();
                step++;
                return;
            }
            if (step == -2)
            {
                Field<UIText>(UIRoot.Instance.Menu,"steamLine").gameObject.SetActive(false);
                CheckEntry("_menuOpen",Field<RectTransform>(Updates,"_settings"));
                Capture("menu");
                step++;
                return;
            }
            if (step == -1)
            {
                Field<UIButton>(Updates,"_menuOpen").onClick();
                step++;
                return;
            }
            if (step == 0)
            {
                Field<UIScreen>(Updates,"_center").CloseInstant();
                Isolate();
                NetSession.Instance.HostSolo();
                step++;
                return;
            }
            Require(!NetworkServer.listen && Achievements.Impl == null && NetSession.Instance.CurrentLobby == 0, "Not isolated");
            switch (step)
            {
                case 1:
                    if (!NetworkServer.active || PlayerNet.Local == null || GameDirector.Instance == null || GameState.Instance == null)
                    {
                        Require(Time.unscaledTime < 35, "solo timeout");
                        return;
                    }
                    for (int id = 1; id <= 3; id++) Join(id);
                    break;
                case 2:
                case 3:
                case 4:
                case 5:
                    Verify(step + 2);
                    for (int i = 0; i < 4; i++) Require(At(i).ServerTeleports == 0, "vanilla position changed");
                    Join(step + 2);
                    break;
                case 6:
                    Verify(8);
                    Report();
                    Log("PASS 4..8 players, original spawns and Mirror end report");
                    Return();
                    break;
                case 7:
                    Verify(8);
                    serial = At(7).ServerTeleports;
                    Limit(4);
                    Verify(8, 4);
                    break;
                case 8:
                    Verify(8, 4);
                    Require(serial == At(7).ServerTeleports, "repeated correction");
                    Limit(8);
                    Leave(2);
                    break;
                case 9:
                    Verify(7);
                    Report();
                    Join(8);
                    break;
                case 10:
                    Verify(8);
                    Log("PASS cabin reset, lower/raise limit, disconnect and replacement");
                    Resources();
                    At(7).ServerTeleport(PlaneLayout.CabinSpawn(0), 0);
                    At(7).ServerSetTether(true, At(7).transform.position, 2);
                    serial = At(7).ServerTeleports;
                    break;
                case 11:
                    Require(At(7).Tethered && At(7).ServerTeleports == serial, "tether disturbed");
                    At(7).ServerSetTether(false, Vector3.zero, 0);
                    At(7).ServerKill("test");
                    break;
                case 12:
                    Require(At(7).IsDead, "death");
                    Report();
                    At(7).ServerRevive(PlaneLayout.CabinSpawn(0), 0, null);
                    break;
                case 13:
                    Verify(8);
                    Log("PASS tether, death and revival");
                    Return();
                    break;
                case 14:
                    Verify(8);
                    // A player earlier in the list returns to a spawn occupied by a later member.
                    At(1).ServerTeleport(PlaneLayout.CabinSpawn(2), 0);
                    break;
                case 15:
                    Verify(8);
                    Log("PASS individual return");
                    blocker = new GameObject("BlockedAisle");
                    blocker.transform.position = new Vector3(0, 2.8f, 6.6f);
                    blocker.AddComponent<BoxCollider>().size = new Vector3(2, 1, 6);
                    Physics.SyncTransforms();
                    Return();
                    serial = At(7).ServerTeleports;
                    break;
                case 16:
                    Require(At(7).ServerTeleports == serial, "blocked aisle used");
                    Destroy(blocker);
                    break;
                case 17:
                    Verify(8);
                    Log("PASS temporary obstruction");
                    At(7).ServerTeleport(PlaneLayout.CabinSpawn(0), 0);
                    At(7).ServerSpectate();
                    // In the starting phase the game revives spectators automatically.
                    // Exercise the actual adapter before the next game simulation tick.
                    serial = At(7).ServerTeleports;
                    var driver = UnityEngine.Object.FindFirstObjectByType<MorePlayer.MaxPlayersBehaviour>();
                    var adapter = driver.GetType().GetField("_spawns", Flags).GetValue(driver);
                    adapter.GetType().GetMethod("Tick", Flags).Invoke(adapter, null);
                    Require(At(7).IsSpectator && At(7).ServerTeleports == serial, "spectator disturbed");
                    Return();
                    break;
                case 18:
                    Verify(8);
                    Log("PASS spectator and group revival");
                    At(7).ServerTeleport(PlaneLayout.CabinSpawn(0), 0);
                    Require(At(7).ServerSit(UnityEngine.Object.FindFirstObjectByType<Mayday.Flight.PilotSeat>()), "sit");
                    serial = At(7).ServerTeleports;
                    break;
                case 19:
                    Require(At(7).IsSeated && At(7).ServerTeleports == serial, "seat disturbed");
                    At(7).ServerReleaseSeat();
                    Return();
                    Log("PASS seated player protected");
                    break;
                case 20:
                    Verify(8);
                    blocker = new GameObject("PersistentBlock");
                    blocker.transform.position = new Vector3(0, 2.8f, 6.6f);
                    blocker.AddComponent<BoxCollider>().size = new Vector3(2, 1, 6);
                    Physics.SyncTransforms();
                    Return();
                    serial = At(7).ServerTeleports;
                    next = Time.unscaledTime + 1.6f;
                    break;
                case 21:
                    Destroy(blocker);
                    break;
                case 22:
                    Require(serial == At(7).ServerTeleports, "retry did not stop");
                    Log("PASS permanent obstruction keeps original spawn");
                    Return();
                    break;
                case 32:
                    foreach (var avatar in UIRoot.Instance.Pause.GetComponentsInChildren<RectTransform>())
                        if (avatar.name == "Avatar" && avatar.parent.name == "Member")
                            avatar.gameObject.AddComponent<CanvasGroup>().alpha = 0;
                    CheckEntry("_pauseOpen",(RectTransform)Field<UIButton>(Updates,"_pauseOpen").transform.parent);
                    Capture("pause");
                    break;
                case 33:
                    Field<UIButton>(Updates,"_pauseOpen").onClick();
                    Field<UIButton>(Field<UIScreen>(Updates,"_center"),"_room").onClick();
                    break;
                case 34:
                    Capture("room");
                    break;
                case 35:
                    var limit = Field<UISelector>(Field<UIScreen>(Updates,"_center"),"_limit");
                    Require(limit.gameObject.activeInHierarchy && limit.Index == 7 && !limit.wrap,"room selector");
                    limit.Step(-1);
                    Verify(8,7);
                    Field<UIScreen>(Updates,"_center").Back();
                    break;
                case 36:
                    var quick = Field<UISelector>(UnityEngine.Object.FindFirstObjectByType<MorePlayer.MaxPlayersBehaviour>(),"_sel");
                    Require(quick.Index == 6 && quick.gameObject.activeInHierarchy,"quick sync");
                    quick.Step(1);
                    Verify(8);
                    Field<UIButton>(Updates,"_pauseOpen").onClick();
                    break;
                case 37:
                    var screen = Field<UIScreen>(Updates,"_center");
                    Field<UIButton>(screen,"_room").onClick();
                    Require(Field<UISelector>(screen,"_limit").Index == 7,"room sync");
                    Field<UIButton>(screen,"_maintenance").onClick();
                    Field<UIButton>(screen,"_automatic").onClick();
                    Field<UIButton>(screen,"_channel").onClick();
                    Require(Field<string>(Updates,"_state") == "idle" && Field<bool>(Updates,"_preview"), "maintenance controls");
                    Log("PASS bidirectional 8-7-8 and back");
                    break;
                case 38:
                    Capture("maintenance");
                    break;
                case 39:
                    Field<UIButton>(Field<UIScreen>(Updates,"_center"),"_channel").onClick();
                    Field<UIButton>(Field<UIScreen>(Updates,"_center"),"_automatic").onClick();
                    Log("PASS");
                    enabled = false;
                    Application.Quit();
                    break;
                default:
                    Verify(8);
                    if (step < 31)
                    {
                        int index = 1 + step % 7;
                        Leave(At(index).connectionToClient.connectionId);
                        Join(100 + step);
                        break;
                    }
                    Report();
                    Log("PASS eight consecutive replacements");
                    At(0).DisplayName = "Captain";
                    UIRoot.Instance.Pause.Open();
                    break;
            }
            step++;
        }
    }
}
