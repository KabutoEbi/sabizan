using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Sabizan
{
    public sealed class PlayerSettings
    {
        public readonly Dictionary<string, Key> Keys = new Dictionary<string, Key>
        {
            { "Forward", Key.W }, { "Back", Key.S }, { "Left", Key.A }, { "Right", Key.D },
            { "Walk", Key.LeftAlt }, { "Sprint", Key.LeftShift }, { "Jump", Key.Space },
            { "Crouch", Key.C }, { "Step", Key.Q }, { "Roll", Key.LeftCtrl },
            { "Climb", Key.E }, { "Sheathe", Key.R }, { "Die", Key.F8 }, { "Deflect", Key.F },
            { "Attack", Key.None }, { "Guard", Key.None }
        };
        public readonly Dictionary<string, int> MouseButtons = new Dictionary<string, int> { { "Attack", 0 }, { "Guard", 1 } };
        public float Sensitivity = .16f, Fov = 65, Volume = .6f, CameraShake = .4f;
        public int Quality = 1;
        public PlayerSettings()
        {
            foreach (var name in new List<string>(Keys.Keys))
            {
                string savedName = name == "Die" && PlayerPrefs.HasKey("key.Respawn") && !PlayerPrefs.HasKey("key.Die") ? "Respawn" : name;
                var key = (Key)PlayerPrefs.GetInt("key." + savedName, (int)Keys[name]);
                if (Enum.IsDefined(typeof(Key), key) && key != Key.Escape) Keys[name] = key;
            }
            foreach (var name in new List<string>(MouseButtons.Keys)) MouseButtons[name] = Mathf.Clamp(PlayerPrefs.GetInt("mouse." + name, MouseButtons[name]), 0, 2);
            Sensitivity = Mathf.Clamp(PlayerPrefs.GetFloat("sensitivity", Sensitivity), .04f, .4f);
            Fov = Mathf.Clamp(PlayerPrefs.GetFloat("fov", Fov), 50, 95);
            Volume = Mathf.Clamp01(PlayerPrefs.GetFloat("volume", Volume));
            CameraShake = Mathf.Clamp01(PlayerPrefs.GetFloat("shake", CameraShake));
            Quality = Mathf.Clamp(PlayerPrefs.GetInt("quality", Quality), 0, QualitySettings.names.Length - 1);
        }
        UnityEngine.InputSystem.Controls.ButtonControl MouseControl(string action)
        {
            if (Mouse.current == null || !MouseButtons.TryGetValue(action, out int index)) return null;
            return index == 0 ? Mouse.current.leftButton : index == 1 ? Mouse.current.rightButton : Mouse.current.middleButton;
        }
        public bool Held(string action) => Keys[action] == Key.None ? MouseControl(action)?.isPressed == true : Keyboard.current != null && Keyboard.current[Keys[action]].isPressed;
        public bool Pressed(string action) => Keys[action] == Key.None ? MouseControl(action)?.wasPressedThisFrame == true : Keyboard.current != null && Keyboard.current[Keys[action]].wasPressedThisFrame;
        public string Label(string action) => Keys[action] != Key.None ? Keys[action].ToString() : MouseButtons.TryGetValue(action, out int button) ? new[] { "Mouse Left", "Mouse Right", "Mouse Middle" }[button] : "Unassigned";
        public void BindMouse(string action, int button)
        {
            int old = MouseButtons[action];
            foreach (var name in new List<string>(MouseButtons.Keys))
                if (name != action && Keys[name] == Key.None && MouseButtons[name] == button) MouseButtons[name] = old;
            MouseButtons[action] = button; Keys[action] = Key.None; Save();
        }
        public void Bind(string action, Key key)
        {
            var old = Keys[action];
            foreach (var name in new List<string>(Keys.Keys)) if (Keys[name] == key) Keys[name] = old;
            Keys[action] = key; Save();
        }
        public void Save()
        {
            foreach (var pair in Keys) PlayerPrefs.SetInt("key." + pair.Key, (int)pair.Value);
            foreach (var pair in MouseButtons) PlayerPrefs.SetInt("mouse." + pair.Key, pair.Value);
            PlayerPrefs.SetFloat("sensitivity", Sensitivity); PlayerPrefs.SetFloat("fov", Fov);
            PlayerPrefs.SetFloat("volume", Volume); PlayerPrefs.SetFloat("shake", CameraShake);
            PlayerPrefs.SetInt("quality", Quality); PlayerPrefs.Save();
            QualitySettings.SetQualityLevel(Quality, true); AudioListener.volume = Volume;
        }
    }
}
