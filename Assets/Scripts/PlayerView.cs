using Sabizan.Core;
using UnityEngine;

namespace Sabizan
{
    public sealed class PlayerView
    {
        public readonly GameObject Root;
        readonly Transform body, head, hair, blade, handle, sheath, wakizashi;
        readonly Transform leftLeg, rightLeg, leftArm, rightArm;
        readonly Renderer bodyRenderer;
        readonly Material cloth, skin, steel, wood, glow;
        readonly ParticleSystem particles;
        readonly AudioSource audio;
        readonly AudioClip hitSound, clashSound, deathSound;
        readonly Ual2Character character;
        readonly Renderer[] placeholderBody;
        int lastEvent = -1;
        Vector3 lastPosition;
        float gait;
        int attackId;
        float lastAttackTime, displayTime;
        public PlayerView(int id)
        {
            Root = new GameObject("Ronin " + id);
            cloth = WorldView.Material(Color.HSVToRGB((id * .17f) % 1, .5f, .52f));
            skin = WorldView.Material(new Color(.73f, .58f, .43f));
            steel = WorldView.Material(new Color(.78f, .85f, .87f));
            wood = WorldView.Material(new Color(.12f, .09f, .07f));
            glow = WorldView.Material(new Color(.35f, .85f, 1), true);
            body = Part("Kimono", PrimitiveType.Capsule, new Vector3(0, 1, 0), new Vector3(.62f, .42f, .4f), cloth);
            bodyRenderer = body.GetComponent<Renderer>();
            head = Part("Head", PrimitiveType.Sphere, new Vector3(0, 1.65f, 0), Vector3.one * .38f, skin);
            hair = Part("Hair", PrimitiveType.Sphere, new Vector3(0, 1.77f, -.03f), new Vector3(.39f, .2f, .36f), wood);
            leftLeg = Part("Left leg", PrimitiveType.Cube, new Vector3(-.17f, .35f, 0), new Vector3(.25f, .7f, .3f), cloth);
            rightLeg = Part("Right leg", PrimitiveType.Cube, new Vector3(.17f, .35f, 0), new Vector3(.25f, .7f, .3f), cloth);
            leftArm = Part("Left sleeve", PrimitiveType.Capsule, new Vector3(-.38f, 1.1f, 0), new Vector3(.23f, .3f, .25f), cloth);
            rightArm = Part("Right sleeve", PrimitiveType.Capsule, new Vector3(.38f, 1.1f, 0), new Vector3(.23f, .3f, .25f), cloth);
            placeholderBody = new[] { bodyRenderer, head.GetComponent<Renderer>(), hair.GetComponent<Renderer>(),
                leftLeg.GetComponent<Renderer>(), rightLeg.GetComponent<Renderer>(),
                leftArm.GetComponent<Renderer>(), rightArm.GetComponent<Renderer>() };
            character = Ual2Character.Create(Root.transform);
            blade = Part("Uchigatana", PrimitiveType.Cube, Vector3.zero, new Vector3(.035f, .07f, SwordMotion.BladeLength), steel);
            handle = Part("Hilt", PrimitiveType.Cube, Vector3.zero, new Vector3(.06f, .08f, 2 * SwordMotion.HalfHilt), wood);
            sheath = Part("Saya", PrimitiveType.Cube, new Vector3(-.3f, .75f, -.35f), new Vector3(.08f, .1f, 1.25f), wood);
            sheath.localRotation = Quaternion.Euler(5, -20, 0);
            wakizashi = Part("Wakizashi", PrimitiveType.Cube, new Vector3(-.33f, .85f, -.1f), new Vector3(.08f, .08f, .65f), wood);
            wakizashi.localRotation = Quaternion.Euler(0, -25, 0);
            var fx = new GameObject("Sparks"); fx.transform.SetParent(Root.transform); fx.transform.localPosition = Vector3.up;
            particles = fx.AddComponent<ParticleSystem>();
            var main = particles.main; main.playOnAwake = false; main.loop = false; main.startLifetime = .4f;
            main.startSpeed = 2; main.startSize = .055f; main.startColor = new Color(1, .85f, .4f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = particles.emission; emission.enabled = false;
            particles.GetComponent<ParticleSystemRenderer>().sharedMaterial = glow;
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            audio = Root.AddComponent<AudioSource>(); audio.spatialBlend = 1; audio.minDistance = 2; audio.maxDistance = 24;
            hitSound = Tone("Hit", 150, .12f); clashSound = Tone("Clash", 1100, .2f); deathSound = Tone("Dissolve", 350, .4f);
        }
        Transform Part(string name, PrimitiveType type, Vector3 position, Vector3 scale, Material material)
        {
            var part = GameObject.CreatePrimitive(type); part.name = name; part.transform.SetParent(Root.transform);
            part.transform.localPosition = position; part.transform.localScale = scale;
            Object.Destroy(part.GetComponent<Collider>()); part.GetComponent<Renderer>().sharedMaterial = material;
            return part.transform;
        }
        static AudioClip Tone(string name, float frequency, float duration)
        {
            int count = (int)(22050 * duration); var samples = new float[count];
            for (int i = 0; i < count; i++)
            {
                float t = i / 22050f, envelope = Mathf.Pow(1 - i / (float)count, 2);
                samples[i] = (Mathf.Sin(2 * Mathf.PI * frequency * t) + .35f * Mathf.Sin(2 * Mathf.PI * frequency * 2.71f * t)) * envelope * .25f;
            }
            var clip = AudioClip.Create(name, count, 1, 22050, false); clip.SetData(samples, 0); return clip;
        }
        public void Update(PlayerState p, bool local, float dt)
        {
            var target = WorldView.Unity(p.Position);
            bool snap = (Root.transform.position - target).sqrMagnitude > 16 || lastEvent < 0;
            Root.transform.position = snap || local ? target : Vector3.Lerp(Root.transform.position, target, 1 - Mathf.Exp(-16 * dt));
            Root.transform.rotation = Quaternion.Slerp(Root.transform.rotation, Quaternion.Euler(0, p.Yaw * Mathf.Rad2Deg, 0), 1 - Mathf.Exp(-25 * dt));
            float speed = (target - lastPosition).magnitude / Mathf.Max(dt, .001f); lastPosition = target;
            gait += Mathf.Min(speed, 8) * dt * 2;
            float stride = Mathf.Sin(gait) * Mathf.Clamp(speed * 4, 0, 25);
            leftLeg.localRotation = Quaternion.Euler(stride, 0, 0); rightLeg.localRotation = Quaternion.Euler(-stride, 0, 0);
            float height = p.Crouched ? .65f : 1;
            body.localPosition = new Vector3(0, height, 0); head.localPosition = new Vector3(0, p.Crouched ? 1.07f : 1.65f, 0);
            hair.localPosition = head.localPosition + new Vector3(0, .12f, -.03f);
            bodyRenderer.sharedMaterial = cloth;
            foreach (var renderer in placeholderBody) renderer.enabled = character == null && !p.Dead;
            sheath.GetComponent<Renderer>().enabled = !p.Dead;
            wakizashi.GetComponent<Renderer>().enabled = !p.Dead;
            UpdateAttackClock(p, dt);
            character?.Update(p, bodyRenderer.sharedMaterial, dt, displayTime);
            bool seppuku = p.Dead && p.Effect == 5;
            if (seppuku)
            {
                bodyRenderer.enabled = true; head.GetComponent<Renderer>().enabled = true;
                wakizashi.GetComponent<Renderer>().enabled = true;
                wakizashi.localPosition = new Vector3(0, .9f, .15f);
                wakizashi.localRotation = Quaternion.identity;
            }
            else { wakizashi.localPosition = new Vector3(-.33f, .85f, -.1f); wakizashi.localRotation = Quaternion.Euler(0, -25, 0); }
            blade.gameObject.SetActive(p.Drawn && !p.Dead); handle.gameObject.SetActive(p.Drawn && !p.Dead);
            if (p.Drawn && !p.Dead)
            {
                GameSimulation.Blade(p, displayTime, out var a, out var b);
                // Apply the same interpolated origin and yaw to both the rig and the sword.
                var origin = WorldView.Unity(p.Position);
                var facing = Quaternion.Euler(0, p.Yaw * Mathf.Rad2Deg, 0);
                var toView = Root.transform.rotation * Quaternion.Inverse(facing);
                var start = Root.transform.position + toView * (WorldView.Unity(a) - origin);
                var end = start + toView * WorldView.Unity(b - a);
                var direction = (end - start).normalized;
                var grip = start - direction * SwordMotion.HalfHilt;
                if (character != null)
                    character.PoseSword(grip, end, p.Guarding ? 1 : SwordMotion.Extension(displayTime));

                handle.SetPositionAndRotation(grip, Quaternion.LookRotation(direction, Root.transform.up));
                blade.SetPositionAndRotation((start + end) * .5f, handle.rotation);
                if (character == null)
                {
                    AimSleeve(rightArm, .38f, grip + direction * .06f, height);
                    AimSleeve(leftArm, -.38f, grip - direction * .06f, height);
                }
            }
            else if (character == null)
            {
                leftArm.localPosition = new Vector3(-.38f, height + .1f, 0);
                rightArm.localPosition = new Vector3(.38f, height + .1f, 0);
                leftArm.localRotation = rightArm.localRotation = Quaternion.identity;
                leftArm.localScale = rightArm.localScale = new Vector3(.23f, .3f, .25f);
            }
            if (lastEvent >= 0 && p.EventId != lastEvent)
            {
                particles.Emit(p.Effect == 3 || p.Effect == 5 ? 48 : 12);
                audio.PlayOneShot(p.Effect == 2 ? clashSound : p.Effect == 3 || p.Effect == 5 ? deathSound : hitSound);
            }
            lastEvent = p.EventId;
            if (p.Rolling && p.DodgeTime > 0) body.localRotation = Quaternion.Euler((1 - p.DodgeTime / .52f) * 360, 0, 0);
            else body.localRotation = Quaternion.identity;
        }
        void AimSleeve(Transform sleeve, float side, Vector3 hand, float height)
        {
            var shoulder = Root.transform.TransformPoint(side, height + .35f, 0);
            sleeve.position = (shoulder + hand) * .5f;
            sleeve.rotation = Quaternion.FromToRotation(Vector3.up, hand - shoulder);
            sleeve.localScale = new Vector3(.23f, Vector3.Distance(shoulder, hand) * .5f, .25f);
        }

        void UpdateAttackClock(PlayerState p, float dt)
        {
            // Advance between 30 Hz samples, never predicting more than one tick ahead.
            if (p.AttackTime != lastAttackTime || attackId != p.AttackId)
                displayTime = p.AttackTime;
            else
                displayTime = Mathf.Max(0, Mathf.Max(p.AttackTime - Rules.Dt, displayTime - dt));
            attackId = p.AttackId;
            lastAttackTime = p.AttackTime;
        }

        public void Dispose()
        {
            character?.Dispose();
            Object.Destroy(Root);
            foreach (var asset in new Object[] { cloth, skin, steel, wood, glow, hitSound, clashSound, deathSound }) Object.Destroy(asset);
        }
    }
}
