// Disposable, isolated menu test only. Never ship this DLL with the mod.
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
            var host = new GameObject("CrewSmoke");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<CrewSmoke>();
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
                TestCapacity();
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
                var pause = UIRoot.Instance.Pause;
                pause.Open();
                var driver = UnityEngine.Object.FindFirstObjectByType<MorePlayer.MaxPlayersBehaviour>();
                driver.GetType().GetMethod("Build", Flags).Invoke(driver, new object[] {pause});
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
                var button = (UIButton)Read(updates, "_open");
                if (button == null || !button.gameObject.activeInHierarchy) throw new Exception("Missing updater UI");
                button.onClick();
                if (!((GameObject)Read(updates,"_panel")).activeInHierarchy) throw new Exception("Update panel");
                Log("Update panel opened through native pause button, status " + Read(updates, "_state"));
                ((UIButton)Read(updates, "_close")).onClick();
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
                    CrashSeq.End = end;
                    var card = RunEndCard.Instance;
                    var method = typeof(RunEndCard).GetMethod("Present", Flags);
                    var role = Activator.CreateInstance(method.GetParameters()[3].ParameterType);
                    method.Invoke(card, new object[] {null, true, end, role, false, false});
                }
            }
            if (step == 4)
            {
                var chips = (IList)Read(RunEndCard.Instance, "chips");
                Log("end chips " + chips.Count);
                if (chips.Count != 8 || (uint)Read(chips[7],"id") != 8) throw new Exception("end roster");
                Log("PASS");
                Finish();
            }
            step++;
        }
    }
}
