// Disposable test copy only. Never ship this DLL with the mod.
using System;
using System.IO;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using Mayday;
using Mayday.UI;
using Mirror;

namespace Doorstop
{
    public static class Entrypoint
    {
        public static void Start()
        {
            if (File.Exists("ExtendedCrew.test-only")) SceneManager.sceneLoaded += Init;
        }

        private static void Init(Scene scene, LoadSceneMode mode)
        {
            SceneManager.sceneLoaded -= Init;
            // Unity shares persistentDataPath across copies. Keep tutorial events in memory.
            var hints = typeof(UIRoot).Assembly.GetType("Mayday.UI.HintStore", true);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            hints.GetField("devProfile", flags).SetValue(null, "ExtendedCrewSmoke");
            if ((bool)hints.GetProperty("Persist", flags).GetValue(null))
                throw new InvalidOperationException("Hint isolation unavailable");
            var host = new GameObject("CrewSmoke");
            UnityEngine.Object.DontDestroyOnLoad(host);
            if (File.Exists("ExtendedCrew.cabin-test")) host.AddComponent<CabinProbe>();
            else host.AddComponent<CrewSmoke>();
        }
    }

    public sealed class CrewSmoke : MonoBehaviour
    {
        const BindingFlags Flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static object Read(object target, string key) => target.GetType().GetField(key, Flags).GetValue(target);
        static void Log(string text) => File.AppendAllText("probe.log", text + Environment.NewLine);
        private int step;
        private float next = 4f;
        private object header;
        private TabPanelCrewStrip strip;
        private EndInfo end;
        private PlayerNet[] full;
        private void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 0.35f;
            try { Check(); }
            catch (Exception ex) { Log("FAIL " + ex); Finish(); }
        }

        private static Type PluginType(string name) => typeof(MorePlayer.MaxPlayersBehaviour).Assembly.GetType("MorePlayer." + name, true);

        private static void TestCapacity()
        {
            var core = PluginType("MaxPlayersCore");
            var change = core.GetMethod("SetLimit", Flags);
            var sync = core.GetMethod("ApplyServerStatic", Flags);
            var server = typeof(NetworkServer);
            var capacity = server.GetField("maxConnections", Flags);
            var listen = server.GetField("listen", Flags);
            var allowed = server.GetMethod("IsConnectionAllowed", Flags);
            var original = capacity.GetValue(null);
            var listening = listen.GetValue(null);
            var all = NetworkServer.connections;
            if (all.Count != 0) throw new Exception("expected empty offline server");
            try
            {
                // Exercise the pure Mirror admission predicate. No Listen(), sockets or lobby.
                listen.SetValue(null, true);
                foreach (int request in new[] { -1, 2, 3, 4, 5, 6, 7, 12 })
                {
                    int n = Math.Min(8, Math.Max(request, 1));
                    change.Invoke(null, new object[] { request });
                    sync.Invoke(null, null);
                    if ((int)capacity.GetValue(null) != n) throw new Exception("cap mismatch");
                    for (int i=0; i<n; i++) all.Add(i, null);
                    if ((bool)allowed.Invoke(null, new object[] {42, "mock"})) throw new Exception("over capacity");
                    all.Remove(n-1);
                    if (!(bool)allowed.Invoke(null, new object[] {42, "mock"})) throw new Exception("vacancy");
                    all.Clear();
                }
                Log("Mirror 1..8 admission PASS");
            }
            finally
            {
                all.Clear();
                listen.SetValue(null, listening);
                capacity.SetValue(null, original);
                change.Invoke(null, new object[] { 8 });
            }
        }

        private static void TestFizzy()
        {
            var assembly = Assembly.Load("FizzySteamworks");
            var type = assembly.GetType("Mirror.FizzySteam.FizzySteamworks", true);
            var server = type.GetField("server", Flags);
            var previous = Transport.active;
            if (server.GetValue(null) != null) throw new Exception("Expected offline transport");
            var go = new GameObject("InactiveTestTransport");
            go.SetActive(false);
            try
            {
                Transport.active = (Transport)go.AddComponent(type);
                var apply = PluginType("MaxPlayersCore").GetMethod("ApplyFizzyServer", Flags);
                foreach (var name in new[] { "LegacyServer", "NextServer" })
                {
                    // Field binding only. Do not create a Steam listen socket or register callbacks.
                    var t = assembly.GetType("Mirror.FizzySteam." + name, true);
                    var instance = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(t);
                    server.SetValue(null, instance);
                    var limit = t.GetField("maxConnections", Flags);
                    limit.SetValue(instance, 4);
                    apply.Invoke(null, null);
                    if ((int)limit.GetValue(instance) != 8) throw new Exception(name);
                }
                Log("PASS FizzySteamworks LegacyServer and NextServer limit fields");
            }
            finally
            {
                server.SetValue(null, null);
                Transport.active = previous;
                UnityEngine.Object.Destroy(go);
            }
        }

        private static void TestCabin()
        {
            var floor = new GameObject("TestFloor");
            floor.transform.position = PlaneLayout.CabinSpawn(0) + new Vector3(0.35f,-0.5f,3);
            var box = floor.AddComponent<BoxCollider>();
            box.size = new Vector3(4, 1, 14);
            Physics.SyncTransforms();
            var find = PluginType("CabinSpawns").GetMethod("TryFind", Flags);
            for (int i=4; i<8; i++)
            {
                var player = PlayerNet.All[i];
                object[] args = { player, i, Vector3.zero };
                if (!(bool)find.Invoke(null, args)) throw new Exception("no spawn");
                var pos = (Vector3)args[2];
                for (int j=0; j<i; j++)
                    if ((PlayerNet.All[j].transform.position-pos).sqrMagnitude < 0.52f)
                        throw new Exception("occupied");
                player.transform.position = pos;
            }
            UnityEngine.Object.Destroy(floor);
            Log("synthetic cabin 8 distinct PASS");
        }

        private void Finish()
        {
            enabled = false;
            PlayerNet.All.Clear();
            Application.Quit();
        }

        private void Check()
        {
            if (step == 0)
            {
                if (NetworkServer.active || NetworkClient.active || PlayerNet.All.Count != 0)
                {
                    enabled = false;
                    Log("Not an empty offline menu");
                    return;
                }
                if (UIRoot.Instance == null || UIRoot.Instance.ScreenLayer == null)
                {
                    if (Time.unscaledTime < 20) return;
                    throw new Exception("no UI");
                }
                Log("menu " + Application.version);
                var initialUpdates = UnityEngine.Object.FindFirstObjectByType<MorePlayer.UpdatePanel>();
                var initialMainButton = (UIButton)Read(initialUpdates, "_menuOpen");
                if (initialMainButton == null || !initialMainButton.gameObject.activeInHierarchy)
                    throw new Exception("Main menu Crew Center entry is not active");
                initialMainButton.onClick();
                var center = (UIScreen)Read(initialUpdates,"_center");
                if (UIRoot.Instance.TopScreen != center || !((UIButton)Read(center,"_remove")).gameObject.activeInHierarchy ||
                    !((UIButton)Read(center,"_action")).gameObject.activeInHierarchy) throw new Exception("main maintenance");
                ((UIButton)Read(center,"_room")).onClick();
                if (((UISelector)Read(center,"_limit")).gameObject.activeInHierarchy) throw new Exception("limit outside room");
                ((UIButton)Read(center,"_help")).onClick();
                if (!((UIText)Read(center,"_guide")).gameObject.activeInHierarchy) throw new Exception("help");
                center.Back();
                if (center.IsOpen || !UIRoot.Instance.Menu.IsOpen) throw new Exception("main back");
                Log("PASS main menu, maintenance, read-only room, help and back");
                if (File.Exists("ExtendedCrew.restart-test") && !File.ReadAllText("ExtendedCrew.cfg").Contains("keep comment"))
                    throw new Exception("startup rewrote config");
                TestCapacity();
                TestFizzy();
                end = new EndInfo { crewIds = new uint[8], crewNames = new string[8], crewDeaths = new byte[8] };
                for (int i = 0; i < 8; i++)
                {
                    var go = new GameObject("Mock" + i);
                    go.SetActive(false);
                    go.transform.position = PlaneLayout.CabinSpawn(i);
                    var controller = go.AddComponent<CharacterController>();
                    controller.center = new Vector3(0, 1f, 0);
                    controller.height = 1.8f;
                    var identity = go.AddComponent<NetworkIdentity>();
                    var p = go.AddComponent<PlayerNet>();
                    typeof(NetworkIdentity).GetField("<netId>k__BackingField", Flags).SetValue(identity, (uint)(i+1));
                    typeof(NetworkBehaviour).GetField("<netIdentity>k__BackingField", Flags).SetValue(p, identity);
                    p.DisplayName = "Crew " + i;
                    PlayerNet.All.Add(p);
                    end.crewIds[i] = p.netId;
                    end.crewNames[i] = p.DisplayName;
                    end.crewDeaths[i] = (byte)i;
                }
                TestCabin();
                full = PlayerNet.All.ToArray();
                var pause = UIRoot.Instance.Pause;
                pause.Open();
                var driver = UnityEngine.Object.FindFirstObjectByType<MorePlayer.MaxPlayersBehaviour>();
                driver.GetType().GetMethod("Build", Flags).Invoke(driver, new object[] { pause });
                var selector = (UISelector)Read(driver, "_sel");
                var opts = (IList)Read(selector, "options");
                if (opts.Count != 8 || selector.Index != 7 || selector.wrap)
                    throw new Exception("pause selector");
                var layout = Read(driver, "_crewLayout");
                layout.GetType().GetMethod("Refresh", Flags).Invoke(layout, new object[] {pause});
                if (Read(layout, "_scroll") == null) throw new Exception("pause scroll");
                Log("pause selector 1..8 and crew scroll PASS");
                // Leave it open for the real LateUpdate hook.
                var screen = UIRoot.Instance.ScreenLayer;
                var ht = typeof(TabPanelCrewStrip).Assembly.GetType("Mayday.UI.TabletHeader");
                header = ht.GetMethod("Create", Flags).Invoke(null, new object[] {screen, screen, 1100f, -50f});
                strip = (TabPanelCrewStrip)Read(header, "crew");
                Log("created mock roster");
            }
            if (step == 1)
            {
                var updates = UnityEngine.Object.FindFirstObjectByType<MorePlayer.UpdatePanel>();
                var button = (UIButton)Read(updates, "_pauseOpen");
                if (button == null || !button.gameObject.activeInHierarchy) throw new Exception("Missing updater UI");
                var mainButton = (UIButton)Read(updates, "_menuOpen");
                if (mainButton == null) throw new Exception("Missing main menu Crew Center entry");
                button.onClick();
                var center = (UIScreen)Read(updates,"_center");
                if (!center.IsOpen || UIRoot.Instance.TopScreen != center) throw new Exception("Crew Center");
                var remove=(UIButton)Read(center,"_remove");
                if (remove==null || !remove.gameObject.activeInHierarchy) throw new Exception("Missing uninstall button");
                var centerLimit = (UISelector)Read(center, "_limit");
                if (centerLimit == null || centerLimit.gameObject.activeInHierarchy || centerLimit.Count != 8)
                    throw new Exception("Missing Crew Center player limit selector");
                Log("Update panel opened through native pause button, status " + Read(updates, "_state"));
                Log("PASS in-game uninstall button");
                Log("PASS main menu Crew Center entry");
                if (File.Exists("ExtendedCrew.restart-test"))
                {
                    remove.onClick();
                    if ((string)Read(updates,"_state")!="removing") throw new Exception("uninstaller launch");
                    Log("REMOVAL OPEN");
                }
                if (File.Exists("ExtendedCrew.update-test"))
                {
                    if ((string)Read(updates, "_state") != "invalid") throw new Exception("lost validation failure");
                    ((UIButton)Read(center, "_action")).onClick();
                }
                ((UIButton)Read(center, "_close")).onClick();
                if (UIRoot.Instance.TopScreen != UIRoot.Instance.Pause) throw new Exception("pause back");
                UIRoot.Instance.Pause.Close();
            }
            if (step == 1 || step == 2 || step == 3)
            {
                var behaviour = UnityEngine.Object.FindFirstObjectByType<MorePlayer.MaxPlayersBehaviour>();
                var adapter = Read(behaviour, "_strip");
                int shown = (int)Read(adapter, "_shown");
                Log("tablet " + PlayerNet.All.Count + " -> " + shown);
                if (shown != (step == 1 ? 8 : step == 2 ? 5 : 0)) throw new Exception("tablet count");
                if (step < 3)
                {
                    var extra = (TabPanelCrewStrip)Read(adapter, "_extra");
                    var more = (RectTransform)Read(strip, "moreRt");
                    if (extra.ShownSlots + 4 != shown || more.gameObject.activeSelf)
                        throw new Exception("strip overflow");
                    var members = (Array)Read(extra, "members");
                    for (int k=0; k<shown-4; k++)
                        if ((PlayerNet)Read(members.GetValue(k),"player") != PlayerNet.All[k+4])
                            throw new Exception("portrait mismatch");
                }
                if (step == 1) PlayerNet.All.RemoveRange(5, 3);
                if (step == 2) PlayerNet.All.RemoveAt(4);
                if (step == 3)
                {
                    PlayerNet.All.AddRange(new[] {full[7],full[4],full[5],full[6]});
                    CrashSeq.End = default;
                    var card = RunEndCard.Instance;
                    var method = typeof(RunEndCard).GetMethod("Present", Flags);
                    var role = Activator.CreateInstance(method.GetParameters()[3].ParameterType);
                    method.Invoke(card, new object[] {null, true, end, role, false, false});
                }
            }
            if (step == 4)
            {
                var driver = UnityEngine.Object.FindFirstObjectByType<MorePlayer.MaxPlayersBehaviour>();
                var adapter = Read(driver, "_strip");
                var members = (Array)Read(Read(adapter, "_extra"), "members");
                if ((int)Read(adapter, "_shown") != 8 || (PlayerNet)Read(members.GetValue(0), "player") != full[7])
                    throw new Exception("tablet regrowth");
                Log("PASS tablet regrowth with reordered members");
                if (((IList)Read(RunEndCard.Instance, "chips")).Count != 6)
                    throw new Exception("invalid report should retain native roster");
                CrashSeq.End = end;
            }
            if (step == 5 || step == 6)
            {
                var chips = (IList)Read(RunEndCard.Instance, "chips");
                Log("end chips " + chips.Count);
                if (step == 5)
                {
                    if (chips.Count != 8) throw new Exception("initial end roster");
                    typeof(RunEndCard).GetMethod("BuildChips", Flags).Invoke(RunEndCard.Instance, null);
                    step++;
                    return;
                }
                if (chips.Count != 8 || (uint)Read(chips[7],"id") != 8) throw new Exception("rebuilt end roster");
                Log("PASS delayed report and redraw");
            }
            if (step >= 7)
            {
                if (File.Exists("ExtendedCrew.update-test"))
                {
                    var ui = UnityEngine.Object.FindFirstObjectByType<MorePlayer.UpdatePanel>();
                    string status = (string)Read(ui, "_state");
                    if ((status == "checking" || status == "downloading") && Time.unscaledTime < 30) return;
                    if (step == 7 && status == "available")
                    {
                        ((UIButton)Read(ui, "_menuOpen")).onClick();
                        ((UIButton)Read(Read(ui,"_center"), "_action")).onClick();
                        step++;
                        return;
                    }
                    if (step != 8 || status != "waiting") throw new Exception("update state " + status);
                    Log("PASS confirmed download and waiting for exit");
                }
                if (File.Exists("ExtendedCrew.restart-test"))
                {
                    var active=UnityEngine.Object.FindFirstObjectByType<MorePlayer.UpdatePanel>();
                    if ((string)Read(active,"_state")=="removing" && Time.unscaledTime<30) return;
                    if ((string)Read(active,"_state")!="installed") throw new Exception("cancellation did not restore controls");
                    Log("PASS uninstall cancelled and controls restored");
                }
                Log("PASS");
                Finish();
            }
            step++;
        }
    }
}
