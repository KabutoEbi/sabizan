using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Sabizan.Core;
using Sabizan.Network;
using UnityEngine;
using UnityEngine.InputSystem;
using NVector3 = System.Numerics.Vector3;
using PlayerInput = Sabizan.Core.PlayerInput;

namespace Sabizan
{
    public sealed class GameManager : MonoBehaviour
    {
        GameServer server;
        GameClient client;
        WorldView world;
        Camera gameCamera;
        PlayerSettings settings;
        readonly Dictionary<int, PlayerView> views = new Dictionary<int, PlayerView>();
        readonly List<PlayerInput> unacked = new List<PlayerInput>();
        readonly Dictionary<int, float> sentAt = new Dictionary<int, float>();
        Snapshot snapshot;
        PlayerState predicted;
        bool dedicated, paused, showSettings, leaving;
        string host = "127.0.0.1", portText = "7777", playerName = "Ronin", status = "", binding;
        int sequence, serverPort = 7777;
        float accumulator, yaw, pitch = .2f, swing, latency, lastMouseTime, cameraKick;
        Buttons pending;
        Vector2 scroll;
        Font font;
        GUIStyle titleStyle, textStyle, smallStyle, buttonStyle, boxStyle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (FindAnyObjectByType<GameManager>() == null) new GameObject("GameManager").AddComponent<GameManager>();
        }
        void Awake()
        {
            Application.runInBackground = true; Application.targetFrameRate = 60;
            Time.fixedDeltaTime = Rules.Dt;
            var args = Environment.GetCommandLineArgs();
            dedicated = args.Contains("--server") || Application.isBatchMode;
            string portArg = Argument(args, "--port");
            if (int.TryParse(portArg, out int p) && p > 0 && p <= 65535) serverPort = p;
            if (dedicated)
            {
                try { server = new GameServer(serverPort); server.Log = Debug.Log; Debug.Log("Sabizan dedicated server TCP :" + server.Port); }
                catch (Exception ex) { Debug.LogError(ex); Application.Quit(1); }
                return;
            }
            settings = new PlayerSettings(); AudioListener.volume = settings.Volume;
            QualitySettings.SetQualityLevel(settings.Quality, true);
            playerName = PlayerPrefs.GetString("name", "Ronin");
            host = PlayerPrefs.GetString("host", "127.0.0.1"); portText = serverPort.ToString();
            foreach (var oldCamera in FindObjectsByType<Camera>()) oldCamera.gameObject.SetActive(false);
            foreach (var light in FindObjectsByType<Light>()) light.enabled = false;
            world = new WorldView();
            gameCamera = new GameObject("TPS Camera").AddComponent<Camera>();
            gameCamera.gameObject.AddComponent<AudioListener>(); gameCamera.nearClipPlane = .12f;
            gameCamera.farClipPlane = 150; gameCamera.fieldOfView = settings.Fov;
            gameCamera.backgroundColor = new Color(.55f, .66f, .7f);
            gameCamera.transform.position = new Vector3(16, 18, -27); gameCamera.transform.LookAt(new Vector3(0, 0, 5));
            string connect = Argument(args, "--connect");
            if (!string.IsNullOrEmpty(connect)) { host = connect; Connect(false); }
        }
        static string Argument(string[] args, string key)
        { int index = Array.IndexOf(args, key); return index >= 0 && index + 1 < args.Length ? args[index + 1] : null; }

        void Update()
        {
            if (!dedicated)
            {
                ReadControls();
                PollClient();
            }
            accumulator += Mathf.Min(Time.unscaledDeltaTime, .2f);
            int budget = 6;
            while (accumulator >= Rules.Dt && budget-- > 0)
            {
                accumulator -= Rules.Dt;
                server?.Tick();
                if (!dedicated) { PollClient(); ClientTick(); }
            }
            if (dedicated) return;
            if (client != null && client.Error.Length > 0 && !leaving)
            { status = client.Error; CloseClient(); }
            RenderPlayers();
        }
        void ReadControls()
        {
            var keyboard = Keyboard.current; var mouse = Mouse.current;
            if (binding != null && keyboard != null)
            {
                foreach (var key in keyboard.allKeys)
                {
                    if (!key.wasPressedThisFrame) continue;
                    if (key.keyCode != Key.Escape) settings.Bind(binding, key.keyCode);
                    binding = null; return;
                }
            }
            if (binding != null && settings.MouseButtons.ContainsKey(binding) && mouse != null)
            {
                int button = mouse.leftButton.wasPressedThisFrame ? 0 : mouse.rightButton.wasPressedThisFrame ? 1 : mouse.middleButton.wasPressedThisFrame ? 2 : -1;
                if (button >= 0) { settings.BindMouse(binding, button); binding = null; return; }
            }
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame && client != null)
            {
                paused = !paused; showSettings = false; pending = Buttons.None; SetCursor(!paused);
            }
            if (client == null || snapshot == null || paused || leaving || mouse == null) return;
            var delta = mouse.delta.ReadValue();
            yaw += delta.x * settings.Sensitivity * Mathf.Deg2Rad;
            yaw = Mathf.Repeat(yaw + Mathf.PI, 2 * Mathf.PI) - Mathf.PI;
            pitch = Mathf.Clamp(pitch - delta.y * settings.Sensitivity * Mathf.Deg2Rad, -1.1f, 1.1f);
            if (delta.sqrMagnitude > 1) { swing = Mathf.Atan2(delta.y, delta.x); lastMouseTime = Time.unscaledTime; }
            if (settings.Pressed("Attack"))
            {
                if (Time.unscaledTime - lastMouseTime > .25f) swing = 0;
                pending |= Buttons.Attack;
            }
            if (settings.Pressed("Jump")) pending |= Buttons.Jump;
            if (settings.Pressed("Sheathe")) pending |= Buttons.Sheathe;
            if (settings.Pressed("Step")) pending |= Buttons.Step;
            if (settings.Pressed("Roll")) pending |= Buttons.Roll;
            if (settings.Pressed("Climb")) pending |= Buttons.Climb;
            if (settings.Pressed("Respawn")) pending |= Buttons.Respawn;
        }
        void ClientTick()
        {
            if (client == null || !client.Connected || snapshot == null || predicted == null || leaving) return;
            var input = new PlayerInput { Sequence = ++sequence, ViewTick = snapshot.Tick, Yaw = yaw, Pitch = -pitch, Swing = swing };
            if (!paused)
            {
                input.X = (settings.Held("Right") ? 1 : 0) - (settings.Held("Left") ? 1 : 0);
                input.Z = (settings.Held("Forward") ? 1 : 0) - (settings.Held("Back") ? 1 : 0);
                input.Buttons = pending;
                if (settings.Held("Walk")) input.Buttons |= Buttons.Walk;
                if (settings.Held("Sprint")) input.Buttons |= Buttons.Sprint;
                if (settings.Held("Crouch")) input.Buttons |= Buttons.Crouch;
                if (settings.Held("Guard")) input.Buttons |= Buttons.Guard;
                if (settings.Held("Deflect")) input.Buttons |= Buttons.Deflect;
            }
            pending = Buttons.None;
            client.Send(input); unacked.Add(input); sentAt[input.Sequence] = Time.unscaledTime;
            if (unacked.Count > 90) { status = "Server stopped acknowledging input"; CloseClient(); return; }
            GameSimulation.MoveActor(predicted, input);
        }
        void PollClient()
        {
            var received = client?.Poll();
            if (received == null) return;
            bool first = snapshot == null;
            snapshot = received;
            var authoritative = snapshot.Players.FirstOrDefault(p => p.Id == snapshot.LocalId);
            if (authoritative == null) return;
            if (first) { yaw = authoritative.Yaw; pitch = .2f; SetCursor(true); status = ""; }
            if (sentAt.TryGetValue(authoritative.Ack, out float time)) latency = Mathf.Lerp(latency, (Time.unscaledTime - time) * 1000, .2f);
            foreach (var key in sentAt.Keys.Where(k => k <= authoritative.Ack).ToArray()) sentAt.Remove(key);
            unacked.RemoveAll(input => input.Sequence <= authoritative.Ack);
            if (predicted != null && authoritative.EventId != predicted.EventId && authoritative.Effect <= 2) cameraKick = .2f;
            predicted = authoritative.Copy();
            foreach (var input in unacked) GameSimulation.MoveActor(predicted, input);
        }
        void RenderPlayers()
        {
            if (snapshot == null) return;
            foreach (var state in snapshot.Players)
            {
                if (!views.TryGetValue(state.Id, out var view)) { view = new PlayerView(state.Id); views.Add(state.Id, view); }
                view.Update(state.Id == snapshot.LocalId && predicted != null ? predicted : state, state.Id == snapshot.LocalId, Time.unscaledDeltaTime);
            }
            foreach (var id in views.Keys.Where(id => !snapshot.Players.Any(p => p.Id == id)).ToArray()) { views[id].Dispose(); views.Remove(id); }
        }
        void LateUpdate()
        {
            if (dedicated || predicted == null) return;
            gameCamera.fieldOfView = settings.Fov;
            var focus = WorldView.Unity(predicted.Position) + Vector3.up * (predicted.Crouched ? 1 : 1.45f);
            var rotation = Quaternion.Euler(pitch * Mathf.Rad2Deg, yaw * Mathf.Rad2Deg, 0);
            var offset = rotation * new Vector3(.55f, .2f, -4.5f);
            float distance = offset.magnitude;
            if (Physics.SphereCast(focus, .2f, offset.normalized, out var hit, distance, 1 << 8, QueryTriggerInteraction.Ignore)) distance = Mathf.Max(.25f, hit.distance - .1f);
            var target = focus + offset.normalized * distance;
            gameCamera.transform.position = Vector3.Lerp(gameCamera.transform.position, target, 1 - Mathf.Exp(-22 * Time.unscaledDeltaTime));
            gameCamera.transform.rotation = rotation;
            cameraKick = Mathf.Max(0, cameraKick - Time.unscaledDeltaTime);
            if (cameraKick > 0) gameCamera.transform.position += UnityEngine.Random.insideUnitSphere * cameraKick * settings.CameraShake * .12f;
        }
        void Connect(bool local)
        {
            if (!int.TryParse(portText, out int port) || port < 1 || port > 65535) { status = "Port must be 1-65535"; return; }
            CloseClient();
            try
            {
                if (local)
                {
                    if (server == null) server = new GameServer(port, loopbackOnly: true);
                    host = "127.0.0.1"; port = server.Port;
                }
                playerName = GameSimulation.CleanName(playerName);
                PlayerPrefs.SetString("name", playerName); PlayerPrefs.SetString("host", host); PlayerPrefs.Save();
                client = new GameClient(host.Trim(), port, playerName);
                status = "Connecting..."; sequence = 0; paused = showSettings = leaving = false;
            }
            catch (Exception ex) { status = ex.Message; }
        }
        IEnumerator Leave()
        {
            leaving = true; client?.Logout(); SetCursor(false);
            yield return new WaitForSecondsRealtime(.15f);
            CloseClient(); status = "Logged out. Character remains for 30 seconds."; leaving = false;
        }
        void CloseClient()
        {
            client?.Dispose(); client = null; snapshot = null; predicted = null; unacked.Clear(); sentAt.Clear();
            foreach (var view in views.Values) view.Dispose(); views.Clear();
            paused = false; pending = Buttons.None; SetCursor(false);
        }
        static void SetCursor(bool locked)
        { Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None; Cursor.visible = !locked; }

        void Styles()
        {
            if (textStyle != null) return;
            font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic", "Meiryo", "Arial" }, 18);
            textStyle = new GUIStyle(GUI.skin.label) { font = font, fontSize = 18, wordWrap = true, richText = false };
            textStyle.normal.textColor = new Color(.94f, .92f, .85f);
            smallStyle = new GUIStyle(textStyle) { fontSize = 14 };
            titleStyle = new GUIStyle(textStyle) { fontSize = 44, fontStyle = FontStyle.Bold };
            buttonStyle = new GUIStyle(GUI.skin.button) { font = font, fontSize = 17, fixedHeight = 38 };
            boxStyle = new GUIStyle(GUI.skin.box) { padding = new RectOffset(24, 24, 18, 18) };
        }
        void OnGUI()
        {
            if (dedicated) return;
            Styles();
            float scale = Mathf.Min(Screen.width / 1280f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, Vector3.one * scale);
            float width = Screen.width / scale, height = Screen.height / scale;
            if (snapshot == null)
            {
                GUILayout.BeginArea(new Rect(60, 48, 510, height - 75), boxStyle);
                GUILayout.Label("SABIZAN", titleStyle);
                GUILayout.Label("ONLINE SWORDPLAY  /  MVP", smallStyle);
                GUILayout.Space(24);
                if (showSettings) SettingsPanel();
                else
                {
                    GUILayout.Label("Name", smallStyle); playerName = GUILayout.TextField(playerName, 20, GUILayout.Height(30));
                    GUILayout.Label("Dedicated server address", smallStyle); host = GUILayout.TextField(host, 128, GUILayout.Height(30));
                    GUILayout.Label("TCP port", smallStyle); portText = GUILayout.TextField(portText, 5, GUILayout.Height(30));
                    GUILayout.Space(12);
                    GUI.enabled = client == null;
                    if (GUILayout.Button("JOIN SERVER", buttonStyle)) Connect(false);
                    if (GUILayout.Button("LOCAL TEST  /  START & JOIN", buttonStyle)) Connect(true);
                    GUI.enabled = true;
                    if (client != null && GUILayout.Button("Cancel", buttonStyle)) { CloseClient(); status = ""; }
                    if (GUILayout.Button("Settings & controls", buttonStyle)) showSettings = true;
                    GUILayout.Space(12); GUILayout.Label(status, smallStyle);
                    GUILayout.Label("Dedicated server: --server --port 7777\nLocal test is loopback only. Open another client to fight.", smallStyle);
                }
                GUILayout.EndArea();
                return;
            }
            var me = snapshot.Players.FirstOrDefault(p => p.Id == snapshot.LocalId);
            if (me == null) return;
            GUILayout.BeginArea(new Rect(30, height - 177, 350, 160), boxStyle);
            GUILayout.Label(me.Name + (me.Drawn ? "   /   DRAWN" : "   /   SHEATHED"), textStyle);
            Bar("HP", me.Hp / Rules.MaxHp, new Color(.74f, .23f, .2f));
            Bar("ST", me.Stamina / Rules.MaxStamina, new Color(.38f, .66f, .49f));
            GUILayout.Label($"K {me.Kills}    D {me.Deaths}    STREAK {me.Streak}", textStyle);
            GUILayout.EndArea();
            GUI.Label(new Rect(width - 370, 24, 340, 32), $"{snapshot.Players.Count(p => p.Connected)}/8  |  30 Hz  |  {latency:0} ms" + (latency > 120 ? "  HIGH PING" : ""), smallStyle);
            GUI.Label(new Rect(30, 22, 1000, 30), $"{settings.Label("Attack")} + direction: slash   |   {settings.Label("Guard")}: guard   |   {settings.Label("Deflect")} + guard: deflect   |   ESC: menu", smallStyle);
            string state = me.Dead ? $"RESPAWN IN {me.RespawnTime:0.0}s" : me.Eating ? $"RESTING  {me.MealTime:0.0}s" : me.Invulnerable > 0 ? $"SPAWN PROTECTION  {me.Invulnerable:0.0}s" : me.ClimbTime > 0 ? "CLIMBING" : "";
            if (state.Length > 0) GUI.Box(new Rect(width / 2 - 180, height - 80, 360, 45), state, buttonStyle);
            DrawNames(width, height, scale);
            if (paused)
            {
                GUILayout.BeginArea(new Rect(width / 2 - 270, 65, 540, height - 100), boxStyle);
                GUILayout.Label("MENU", titleStyle);
                GUILayout.Label("The world continues while this menu is open.", smallStyle);
                if (showSettings) SettingsPanel();
                else
                {
                    if (GUILayout.Button("Resume", buttonStyle)) { paused = false; SetCursor(true); }
                    if (GUILayout.Button("Settings & controls", buttonStyle)) showSettings = true;
                    if (GUILayout.Button("Respawn (adds one death)", buttonStyle)) { pending |= Buttons.Respawn; paused = false; SetCursor(true); }
                    GUI.enabled = !leaving;
                    if (GUILayout.Button("Log out", buttonStyle)) StartCoroutine(Leave());
                    GUI.enabled = true;
                }
                GUILayout.EndArea();
            }
        }
        void Bar(string name, float value, Color color)
        {
            var rect = GUILayoutUtility.GetRect(280, 20);
            GUI.color = new Color(.1f, .12f, .13f, .95f); GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = color; GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width * Mathf.Clamp01(value), rect.height), Texture2D.whiteTexture);
            GUI.color = Color.white; GUI.Label(rect, $" {name}  {Mathf.CeilToInt(value * 100)}", smallStyle);
        }
        void DrawNames(float width, float height, float scale)
        {
            foreach (var player in snapshot.Players)
            {
                if (player.Id == snapshot.LocalId || player.Dead || !views.TryGetValue(player.Id, out var view)) continue;
                var head = view.Root.transform.position + Vector3.up * 2.15f;
                if (Vector3.Distance(gameCamera.transform.position, head) > 20) continue;
                var cam = gameCamera.transform.position;
                if (WorldMap.Occluded(new NVector3(cam.x, cam.y, cam.z), new NVector3(head.x, head.y, head.z))) continue;
                var screen = gameCamera.WorldToScreenPoint(head);
                if (screen.z <= 0) continue;
                var style = new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleCenter };
                GUI.Label(new Rect(screen.x / scale - 100, height - screen.y / scale, 200, 24), player.Name + (player.Connected ? "" : " [logout]"), style);
            }
        }
        void SettingsPanel()
        {
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.MaxHeight(420));
            GUILayout.Label($"Mouse sensitivity  {settings.Sensitivity:0.00}", smallStyle); settings.Sensitivity = GUILayout.HorizontalSlider(settings.Sensitivity, .04f, .4f);
            GUILayout.Label($"Field of view  {settings.Fov:0}", smallStyle); settings.Fov = GUILayout.HorizontalSlider(settings.Fov, 50, 95);
            GUILayout.Label("Camera shake", smallStyle); settings.CameraShake = GUILayout.HorizontalSlider(settings.CameraShake, 0, 1);
            GUILayout.Label("Volume", smallStyle); settings.Volume = GUILayout.HorizontalSlider(settings.Volume, 0, 1); AudioListener.volume = settings.Volume;
            GUILayout.Label("Graphics quality", smallStyle);
            settings.Quality = GUILayout.SelectionGrid(settings.Quality, QualitySettings.names, 2);
            GUILayout.Space(12); GUILayout.Label(binding == null ? "Click a binding to change it (ESC cancels)" : "Press a key" + (settings.MouseButtons.ContainsKey(binding) ? " or mouse button" : "") + " for " + binding, smallStyle);
            foreach (var entry in settings.Keys.ToArray())
            {
                GUILayout.BeginHorizontal(); GUILayout.Label(entry.Key, smallStyle);
                if (GUILayout.Button(settings.Label(entry.Key), GUILayout.Width(190), GUILayout.Height(28))) binding = entry.Key;
                GUILayout.EndHorizontal();
            }
            GUILayout.Label("Swing direction follows your latest mouse movement.\nDeflect redirects a strike with a narrower guard.\nStep and roll have no invulnerability.", smallStyle);
            GUILayout.EndScrollView();
            if (GUILayout.Button("Save & back", buttonStyle)) { settings.Save(); binding = null; showSettings = false; }
        }
        void OnApplicationQuit() { client?.Logout(); }
        void OnDestroy()
        {
            client?.Dispose(); server?.Dispose();
            foreach (var view in views.Values) view.Dispose();
            world?.Dispose(); if (gameCamera != null) Destroy(gameCamera.gameObject); if (font != null) Destroy(font);
            if (!dedicated) SetCursor(false);
        }
    }
}
