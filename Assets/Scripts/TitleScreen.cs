using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Sabizan
{
    public sealed class TitleScreen : MonoBehaviour
    {
        public const string LobbyScene = "SampleScene";

        Font font;
        GUIStyle labelStyle;
        bool openingLobby;

        void Start()
        {
            string[] args = Environment.GetCommandLineArgs();
            int connect = Array.IndexOf(args, "--connect");
            if (Application.isBatchMode || Array.IndexOf(args, "--server") >= 0 ||
                (connect >= 0 && connect + 1 < args.Length && !string.IsNullOrEmpty(args[connect + 1])))
            {
                OpenLobby();
                return;
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic", "Meiryo", "Arial" }, 18);
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame))
                OpenLobby();
        }

        void OpenLobby()
        {
            if (openingLobby) return;
            openingLobby = true;
            SceneManager.LoadScene(LobbyScene);
        }

        void OnGUI()
        {
            if (openingLobby) return;

            if (labelStyle == null)
            {
                labelStyle = new GUIStyle(GUI.skin.label)
                {
                    font = font,
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold
                };
                labelStyle.normal.textColor = Color.white;
            }

            var previousMatrix = GUI.matrix;
            var previousColor = GUI.color;
            float scale = Mathf.Min(Screen.width / 1280f, Screen.height / 720f);
            var offset = new Vector3((Screen.width - 1280 * scale) / 2, (Screen.height - 720 * scale) / 2);
            GUI.matrix = Matrix4x4.TRS(offset, Quaternion.identity, new Vector3(scale, scale, 1));

            Label(new Rect(430, 205, 420, 118), "錆斬", 90);
            bool start = Action(new Rect(489, 352, 302, 62), "はじめる", new Color32(164, 33, 39, 255));
            bool quit = Action(new Rect(489, 428, 302, 50), "終了", new Color32(44, 45, 42, 255));

            GUI.color = previousColor;
            GUI.matrix = previousMatrix;
            if (start) OpenLobby();
            if (quit) Application.Quit();
        }

        bool Action(Rect rect, string text, Color color)
        {
            if (rect.Contains(Event.current.mousePosition))
                color = Color.Lerp(color, Color.white, .15f);
            Fill(rect, color);
            bool pressed = GUI.Button(rect, GUIContent.none, GUIStyle.none);
            Label(rect, text, 23);
            return pressed;
        }

        void Label(Rect rect, string text, int size)
        {
            labelStyle.fontSize = size;
            GUI.color = Color.white;
            GUI.Label(rect, text, labelStyle);
        }

        static void Fill(Rect rect, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        void OnDestroy()
        {
            if (font != null) Destroy(font);
        }
    }
}
