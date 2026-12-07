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
        readonly SkinnedMeshRenderer[] meshes;
        readonly PlayableGraph graph;
        readonly AnimationLayerMixerPlayable layers;
        readonly AnimationClipPlayable upperAttack;
        readonly AvatarMask upperBody;
        AnimationClipPlayable playable;
        string current;
        float elapsed;
        int attackId;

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
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            graph = PlayableGraph.Create("UAL2 character");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var output = AnimationPlayableOutput.Create(graph, "Character pose", animator);
            layers = AnimationLayerMixerPlayable.Create(graph, 2);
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
                upperAttack = AnimationClipPlayable.Create(graph, storeAttack);
                upperAttack.SetSpeed(0);
                upperAttack.SetApplyFootIK(false);
                graph.Connect(upperAttack, 0, layers, 1);
            }
            graph.Play();
        }

        public void Update(PlayerState state, Material material, float dt)
        {
            model.SetActive(!state.Dead);
            if (state.Dead) return;

            foreach (var mesh in meshes) mesh.sharedMaterial = material;
            model.transform.localScale = new Vector3(1, state.Crouched ? Rules.CrouchHeight / Rules.Height : 1, 1);
            float speed = Rules.Flat(state.Velocity).Length();
            string next = SelectClip(state, speed);
            bool attackWithMask = next == DefaultAttack && upperAttack.IsValid();
            if (attackWithMask) next = SelectMovementClip(state, speed);
            if (current != next || (next == DefaultAttack && attackId != state.AttackId))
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
            attackId = state.AttackId;
            var animation = playable.GetAnimationClip();
            elapsed += dt * (next == "Walk_Carry_Loop" ? Mathf.Clamp(speed / 2, .5f, 3) : 1);
            float time = next == DefaultAttack
                ? animation.length * Mathf.Clamp01(1 - state.AttackTime / Rules.AttackDuration)
                : elapsed;
            bool loop = next.EndsWith("_Loop", StringComparison.Ordinal);
            playable.SetTime(loop && animation.length > 0 ? time % animation.length : Mathf.Min(time, animation.length));
            layers.SetInputWeight(1, attackWithMask ? 1 : 0);
            if (attackWithMask)
                upperAttack.SetTime(storeAttack.length * Mathf.Clamp01(1 - state.AttackTime / Rules.AttackDuration));
            graph.Evaluate(dt);
        }

        static string SelectClip(PlayerState state, float speed)
        {
            if (state.Eating) return "Consume";
            if (state.ClimbTime > 0) return "ClimbUp_1m";
            if (state.DodgeTime > 0) return "Sword_Dash";
            if (state.Attacking) return DefaultAttack;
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
