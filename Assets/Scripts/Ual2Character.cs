using System;
using System.Collections.Generic;
using Sabizan.Core;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Sabizan
{
    sealed class Ual2Character
    {
        const string AssetPath = "UAL2/UAL2_Standard";
        const string DefaultAttack = "Sword_Regular_A";
        const string StoreAttack = "FreeSwordAnimation/slash1";
        static Dictionary<string, AnimationClip> clips;
        static AnimationClip storeAttack;

        readonly GameObject model;
        readonly Transform chest;
        readonly SwordArm left, right;
        readonly SkinnedMeshRenderer[] meshes;
        readonly PlayableGraph graph;
        readonly AnimationLayerMixerPlayable layers;
        readonly AnimationClipPlayable attack, recovery;
        readonly AvatarMask upperBody;
        AnimationClipPlayable playable;
        string current;
        float elapsed;

        public static Ual2Character Create(Transform parent)
        {
            var prefab = Resources.Load<GameObject>(AssetPath);
            if (prefab == null || prefab.GetComponent<Animator>()?.avatar?.isValid != true ||
                prefab.GetComponentInChildren<SkinnedMeshRenderer>() == null)
                return null;

            if (clips == null)
            {
                clips = new Dictionary<string, AnimationClip>();
                foreach (var asset in Resources.LoadAll<AnimationClip>(AssetPath))
                    if (asset.humanMotion) clips[asset.name.Substring(asset.name.LastIndexOf('|') + 1)] = asset;
                storeAttack = Resources.Load<AnimationClip>(StoreAttack);
                if (storeAttack != null && (!storeAttack.humanMotion || storeAttack.length <= 0))
                    storeAttack = null;
            }
            if (!clips.ContainsKey("Idle_FoldArms_Loop")) return null;
            return new Ual2Character(UnityEngine.Object.Instantiate(prefab, parent, false));
        }

        Ual2Character(GameObject model)
        {
            this.model = model;
            meshes = model.GetComponentsInChildren<SkinnedMeshRenderer>();
            var animator = model.GetComponent<Animator>();
            chest = animator.GetBoneTransform(HumanBodyBones.Chest) ?? animator.GetBoneTransform(HumanBodyBones.Spine);
            left = new SwordArm(animator, false);
            right = new SwordArm(animator, true);
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            graph = PlayableGraph.Create("UAL2 character");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var output = AnimationPlayableOutput.Create(graph, "Character pose", animator);
            layers = AnimationLayerMixerPlayable.Create(graph, 3);
            output.SetSourcePlayable(layers);
            if (storeAttack != null)
            {
                upperBody = new AvatarMask();
                upperBody.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Root, false);
                upperBody.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftLeg, false);
                upperBody.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightLeg, false);
                upperBody.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFootIK, false);
                upperBody.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFootIK, false);
                layers.SetLayerMaskFromAvatarMask(1, upperBody);
                attack = ConnectClip(storeAttack, 1);
            }
            else if (clips.TryGetValue(DefaultAttack, out var slash))
            {
                attack = ConnectClip(slash, 1);
                if (clips.TryGetValue(DefaultAttack + "_Rec", out var recover))
                    recovery = ConnectClip(recover, 2);
            }
            graph.Play();
        }

        AnimationClipPlayable ConnectClip(AnimationClip clip, int layer)
        {
            var source = AnimationClipPlayable.Create(graph, clip);
            source.SetSpeed(0);
            source.SetApplyFootIK(false);
            graph.Connect(source, 0, layers, layer);
            return source;
        }

        public void Update(PlayerState state, Material material, float dt, float attackTime)
        {
            model.SetActive(!state.Dead);
            if (state.Dead) return;

            foreach (var mesh in meshes) mesh.sharedMaterial = material;
            model.transform.localScale = new Vector3(1, state.Crouched ? Rules.CrouchHeight / Rules.Height : 1, 1);
            float speed = Rules.Flat(state.Velocity).Length();
            string next = SelectClip(state, speed);
            if (current != next)
            {
                if (playable.IsValid()) graph.DestroyPlayable(playable);
                if (!clips.TryGetValue(next, out var clip)) clip = clips["Idle_FoldArms_Loop"];
                playable = AnimationClipPlayable.Create(graph, clip);
                playable.SetSpeed(0);
                graph.Connect(playable, 0, layers, 0);
                layers.SetInputWeight(0, 1);
                current = next;
                elapsed = 0;
            }
            var animation = playable.GetAnimationClip();
            elapsed += dt * (next == "Walk_Carry_Loop" ? Mathf.Clamp(speed / 2, .5f, 3) : 1);
            bool loop = next.EndsWith("_Loop", StringComparison.Ordinal);
            playable.SetTime(loop && animation.length > 0 ? elapsed % animation.length : Mathf.Min(elapsed, animation.length));
            UpdateAttack(state, attackTime);
            graph.Evaluate(dt);
        }

        // Run after graph.Evaluate so the clip cannot overwrite the grip this frame.
        public void PoseSword(Vector3 grip, Vector3 tip, float extension)
        {
            var rig = model.transform;
            var axis = (tip - grip).normalized;
            if (chest != null)
            {
                var shoulders = right.Shoulder - left.Shoulder;
                float current = Vector3.SignedAngle(Vector3.ProjectOnPlane(shoulders, rig.up), rig.right, rig.up);
                float turn = Vector3.Dot(axis, rig.right) * 32 * extension;
                float lean = -Vector3.Dot(axis, rig.up) * 12 * extension;
                chest.rotation = Quaternion.AngleAxis(turn - current, rig.up)
                    * Quaternion.AngleAxis(lean, rig.right) * chest.rotation;
            }

            // Work before the crouch scale so the elbow triangle keeps its bone lengths.
            var center = rig.InverseTransformPoint(grip);
            var end = rig.InverseTransformPoint(tip);
            var pose = GripFrame(end - center);
            // Shift weight toward the hand furthest out of reach, keeping the
            // simulated sword fixed for both the renderer and the hit test.
            if (chest != null)
            {
                var adjustment = right.ReachError(center, pose);
                adjustment += left.ReachError(center - adjustment, pose);
                chest.position += rig.TransformVector(Vector3.ClampMagnitude(adjustment, .18f));
            }
            right.Reach(center, pose);
            left.Reach(center, pose);
        }

        static Quaternion GripFrame(Vector3 blade)
        {
            var axis = blade.normalized;
            var knuckles = Quaternion.FromToRotation(Vector3.forward, axis) * Vector3.down;
            return Quaternion.LookRotation(axis, knuckles);
        }

        sealed class SwordArm
        {
            readonly Transform rig, upper, elbow, wrist;
            readonly Quaternion handFromGrip;
            readonly float side, upperLength, lowerLength, palmLength;
            public Vector3 Shoulder => upper.position;

            public SwordArm(Animator animator, bool isRight)
            {
                rig = animator.transform;
                side = isRight ? 1 : -1;
                upper = animator.GetBoneTransform(isRight ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm);
                elbow = animator.GetBoneTransform(isRight ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm);
                wrist = animator.GetBoneTransform(isRight ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
                upperLength = Vector3.Distance(upper.position, elbow.position);
                lowerLength = Vector3.Distance(elbow.position, wrist.position);

                // The hilt runs from the little finger toward the index finger on each hand.
                var index = animator.GetBoneTransform(isRight ? HumanBodyBones.RightIndexProximal : HumanBodyBones.LeftIndexProximal);
                var little = animator.GetBoneTransform(isRight ? HumanBodyBones.RightLittleProximal : HumanBodyBones.LeftLittleProximal);
                if (index == null || little == null)
                {
                    palmLength = .09f;
                    handFromGrip = Quaternion.Inverse(animator.transform.rotation) * wrist.rotation;
                    return;
                }
                var palm = (index.position + little.position) * .5f - wrist.position;
                palmLength = palm.magnitude * .85f;
                handFromGrip = Quaternion.Inverse(Quaternion.LookRotation(index.position - little.position, palm)) * wrist.rotation;
            }

            Vector3 WristOffset(Quaternion frame)
            {
                var palm = frame * Quaternion.AngleAxis(-side * 35, Vector3.forward);
                return frame * Vector3.forward * (side * .065f) - palm * Vector3.up * palmLength;
            }

            public Vector3 ReachError(Vector3 center, Quaternion frame)
            {
                var delta = center + WristOffset(frame) - rig.InverseTransformPoint(Shoulder);
                return delta - Vector3.ClampMagnitude(delta, upperLength + lowerLength - .015f);
            }

            public void Reach(Vector3 center, Quaternion frame)
            {
                var shoulder = rig.InverseTransformPoint(Shoulder);
                var target = center + WristOffset(frame);
                // Let the clavicle follow a long reach before solving the elbow.
                if ((target - shoulder).magnitude > upperLength + lowerLength - .03f && upper.parent != null)
                {
                    var clavicle = upper.parent;
                    var rest = clavicle.rotation;
                    AimBone(clavicle, upper, target);
                    float reach = (target - shoulder).magnitude - upperLength - lowerLength + .03f;
                    clavicle.rotation = Quaternion.RotateTowards(rest, clavicle.rotation, Mathf.Min(48, reach * 300));
                    shoulder = rig.InverseTransformPoint(Shoulder);
                }
                var delta = target - shoulder;
                float distance = Mathf.Max(delta.magnitude, .001f);
                var axis = delta / distance;
                var pole = Vector3.ProjectOnPlane(new Vector3(side * .75f, -1, -.35f), axis).normalized;
                float along = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) / (2 * distance);
                float bend = Mathf.Sqrt(Mathf.Max(0, upperLength * upperLength - along * along));
                var joint = shoulder + axis * along + pole * bend;
                AimBone(upper, elbow, joint);
                AimBone(elbow, wrist, target);
                wrist.rotation = rig.rotation * frame * Quaternion.AngleAxis(-side * 35, Vector3.forward) * handFromGrip;
            }

            void AimBone(Transform bone, Transform child, Vector3 target)
            {
                var start = rig.InverseTransformPoint(bone.position);
                var current = rig.InverseTransformPoint(child.position) - start;
                var rotation = Quaternion.FromToRotation(current, target - start);
                bone.rotation = rig.rotation * rotation * Quaternion.Inverse(rig.rotation) * bone.rotation;
            }
        }

        void UpdateAttack(PlayerState state, float remaining)
        {
            if (!attack.IsValid()) return;
            if (remaining <= 0)
            {
                layers.SetInputWeight(1, 0);
                layers.SetInputWeight(2, 0);
                return;
            }

            // UAL2 winds up through frame 5 and finishes the cut around frame 11 of 13.
            // The optional upper-body clip includes its own return to stance.
            float windup = Mathf.Clamp01((Rules.AttackDuration - remaining) / Rules.Windup);
            // Sample the clip at the actual sword angle, including drag and recoil.
            GameSimulation.Blade(state, remaining, out var root, out var tip);
            var local = Quaternion.Euler(0, -state.Yaw * Mathf.Rad2Deg, 0) * WorldView.Unity(tip - root);
            var aim = Quaternion.Euler(-state.Pitch * Mathf.Rad2Deg, 0, 0);
            var plane = aim * new Vector3(Mathf.Cos(state.Swing), Mathf.Sin(state.Swing), 0);
            float swing = Mathf.InverseLerp(-1.28f, 1.28f, Mathf.Atan2(Vector3.Dot(local, plane), Vector3.Dot(local, aim * Vector3.forward)));
            float recover = Mathf.Clamp01(1 - remaining / Rules.Recovery);
            bool interrupted = state.Stun > 0 && remaining <= Rules.Recovery;
            const float followThrough = .2f;
            bool returning = !interrupted && recovery.IsValid() && recover > followThrough;
            float weight = Mathf.SmoothStep(0, 1, windup * 2) * Mathf.SmoothStep(0, 1, (1 - recover) * 3);
            layers.SetInputWeight(1, returning ? 0 : weight);
            layers.SetInputWeight(2, returning ? weight : 0);
            if (returning)
            {
                recovery.SetTime(recovery.GetAnimationClip().length * Mathf.InverseLerp(followThrough, 1, recover));
                return;
            }

            float start = storeAttack == null ? 5f / 13 : .3f;
            float end = storeAttack == null ? 11f / 13 : .7f;
            float progress = start * (1 - (1 - windup) * (1 - windup)) + (end - start) * swing;
            if (!interrupted)
                progress += (1 - end) * (recovery.IsValid() ? recover / followThrough : recover);
            attack.SetTime(attack.GetAnimationClip().length * progress);
        }

        static string SelectClip(PlayerState state, float speed)
        {
            if (state.Eating) return "Consume";
            if (state.ClimbTime > 0) return "ClimbUp_1m";
            if (state.DodgeTime > 0) return "Sword_Dash";
            if (state.Attacking) return SelectMovementClip(state, speed);
            if (state.Stun > 0) return "Hit_Knockback";
            if (state.Guarding) return "Sword_Block";
            return SelectMovementClip(state, speed);
        }

        static string SelectMovementClip(PlayerState state, float speed)
        {
            if (!state.Grounded) return state.Velocity.Y > 0 ? "NinjaJump_Start" : "NinjaJump_Idle_Loop";
            return speed > .15f ? "Walk_Carry_Loop" : "Idle_FoldArms_Loop";
        }

        public void Dispose()
        {
            graph.Destroy();
            if (upperBody != null) UnityEngine.Object.Destroy(upperBody);
        }
    }
}
