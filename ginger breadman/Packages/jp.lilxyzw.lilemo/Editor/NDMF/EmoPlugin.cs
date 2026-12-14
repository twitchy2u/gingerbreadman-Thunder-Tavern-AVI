using System.Collections.Generic;
using System.Linq;
using jp.lilxyzw.lilemo;
using jp.lilxyzw.lilemo.runtime;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using UnityEngine;
using UnityEditor;

#if LIL_EMOCK
using jp.lilxyzw.emock;
using jp.lilxyzw.emock.Editor;
#endif

[assembly: ExportsPlugin(typeof(EmoPlugin))]

namespace jp.lilxyzw.lilemo
{
    [RunsOnAllPlatforms]
    internal class EmoPlugin : Plugin<EmoPlugin>
    {
        public override string QualifiedName => "jp.lilxyzw.lilemo";
        public override string DisplayName => "lilEmo";

        protected override void Configure()
        {
            var Generating = InPhase(BuildPhase.Generating).BeforePlugin("nadena.dev.modular-avatar").AfterPlugin("net.rs64.tex-trans-tool");
            #if LIL_VRCSDK3A
            Generating.Run("Generate Animations and MA Components", ctx =>
            {
                if (!ctx.AvatarRootObject.GetComponentInChildren<Emo>(true)) return;

                var settings = ctx.AvatarRootObject.GetComponentInChildren<EmoSettings>(true);
                var icons = PreviewHelper.Capture(ctx.AvatarRootObject, settings);
                VRChatModule.Setup(ctx.AvatarRootObject, out var blinkBinding);

                // MA用一時オブジェクト
                var tempObject = new GameObject("Expressions");
                tempObject.transform.parent = ctx.AvatarRootTransform;

                ModularAvatarMergeAnimator maAnimator;
                if (settings && settings.gameObject.GetComponent<ModularAvatarMergeAnimator>().Is(out ModularAvatarMergeAnimator mergeAnimator))
                {
                    maAnimator = mergeAnimator;
                }
                else
                {
                    maAnimator = tempObject.AddComponent<ModularAvatarMergeAnimator>();
                }
                maAnimator.pathMode = MergeAnimatorPathMode.Absolute;

                var maParameters = tempObject.AddComponent<ModularAvatarParameters>();
                void AddParameter(string name, ParameterSyncType type, bool localOnly, bool saved, float defaultValue)
                {
                    maParameters.parameters.Add(new()
                    {
                        nameOrPrefix = name,
                        internalParameter = false,
                        isPrefix = false,
                        syncType = type,
                        localOnly = localOnly,
                        defaultValue = defaultValue,
                        saved = saved,
                    });
                }
                AddParameter(EmoProcessor.parameterName, ParameterSyncType.Int, false, false, 0);

                // コンポーネントをAnimatorControllerに変換
                // ついでにメニュー追加
                bool containsRootMenu = false;
                var controller = EmoProcessor.Process(ctx.AvatarRootObject, settings, blinkBinding, (emo, i) =>
                {
                    GameObject gameObject = null;
                    if (emo) gameObject = emo.gameObject;
                    else if (ctx.AvatarRootObject.GetComponentInChildren<EmoIdlePlaceholder>().Is(out EmoIdlePlaceholder placeholder)) gameObject = placeholder.gameObject;

                    if (!gameObject || !gameObject.GetComponentInParent<ModularAvatarMenuInstaller>())
                    {
                        if(emo) gameObject = new GameObject(gameObject.name);
                        else gameObject = new GameObject("Idle");
                        gameObject.transform.parent = tempObject.transform;
                        containsRootMenu = true;
                    }

                    var item = gameObject.AddComponent<ModularAvatarMenuItem>();
                    item.label = gameObject.name;
                    item.PortableControl.Type = PortableControlType.Toggle;
                    item.PortableControl.Parameter = EmoProcessor.parameterName;
                    item.PortableControl.Value = i;
                    if (emo) item.PortableControl.Icon = icons[emo];
                });
                maAnimator.animator = controller;

                var tracker = ctx.AvatarRootObject.GetComponentInChildren<EmoTracker>(true);
                if (tracker)
                {
                    // アイトラッキング切り替え 同期しない
                    AddParameter(EmoProcessor.parameterNameFTBlinkActive, ParameterSyncType.Bool, true, true, 0);

                    // 同期用パラメーター
                    AddParameter(EmoProcessor.parameterNameFTBit0, ParameterSyncType.Bool, false, false, 0);
                    AddParameter(EmoProcessor.parameterNameFTBit1, ParameterSyncType.Bool, false, false, 0);

                    // 左右合わせたまばたき 同期
                    // パラメーターの消費が無駄なのでEyesClosedAmount使いたい
                    AddParameter(EmoProcessor.parameterNameVRCFTEyeLid, ParameterSyncType.Float, false, false, 0.75f);

                    // 左右独立のまばたき 同期しない
                    // ウィンクの判定のみに使用
                    AddParameter(EmoProcessor.parameterNameVRCFTEyeLidLeft, ParameterSyncType.Float, true, false, 0.75f);
                    AddParameter(EmoProcessor.parameterNameVRCFTEyeLidRight, ParameterSyncType.Float, true, false, 0.75f);

                    {
                        var gameObject = new GameObject(EmoProcessor.parameterNameFTBlinkActive);
                        gameObject.transform.parent = tempObject.transform;
                        containsRootMenu = true;

                        var item = gameObject.AddComponent<ModularAvatarMenuItem>();
                        item.label = "Track EyeLid";
                        item.PortableControl.Type = PortableControlType.Toggle;
                        item.PortableControl.Parameter = EmoProcessor.parameterNameFTBlinkActive;
                        item.PortableControl.Value = 1;
                    }
                }

                // MenuInstaller配下にないEmoがあった場合はメニューを作成
                if (containsRootMenu)
                {
                    var maMenuInstaller = tempObject.AddComponent<ModularAvatarMenuInstaller>();
                    maMenuInstaller.installTargetMenu = VRChatModule.GetDescriptor(ctx.AvatarRootObject).expressionsMenu;

                    var maMenuItem = tempObject.AddComponent<ModularAvatarMenuItem>();
                    maMenuItem.PortableControl.Type = PortableControlType.SubMenu;
                    maMenuItem.MenuSource = SubmenuSource.Children;
                }

                // ダンスワールド対応
                controller.layers[0].stateMachine.AddStateMachineBehaviour<ModularAvatarMMDLayerControl>().DisableInMMDMode = true;
                controller.layers[1].stateMachine.AddStateMachineBehaviour<ModularAvatarMMDLayerControl>().DisableInMMDMode = true;
            }).PreviewingWith(new PreviewEmo());
            #elif LIL_EMOCK
            Generating.Run("Generate Animations and MA Components", ctx => EmoProcessor.ProcessEmock(ctx.AvatarRootObject)).PreviewingWith(new PreviewEmo());
            #endif

            Generating.Run("Remove Components", ctx =>
            {
                foreach (var e in ctx.AvatarRootObject.GetComponentsInChildren<EmoEditorOnly>(true)) Object.DestroyImmediate(e);
            });

            #if LIL_EMOCK
            var Optimizing = InPhase(BuildPhase.Optimizing);
            Optimizing.Run("Optimize Emocknetwork", ctx =>
            {
                if (!ctx.AvatarRootObject.GetComponentInChildren<EmockAnimator>().Is(out EmockAnimator emockAnimator)) return;
                foreach (var clip in emockAnimator.clips) EmockClipConverter.Optimize(clip, clip == emockAnimator.clips[0]);
                emockAnimator.clips[0] = EmockClipConverter.GetDefaultClip(emockAnimator.clips);

                var controller = ctx.AvatarRootObject.GetComponentInChildren<EmockController>(true);
                var menuItems = ctx.AvatarRootObject.GetComponentsInChildren<EmockMenuItem>(true);
                foreach (var menuItem in menuItems) menuItem.controller = controller;
            });
            #endif
        }
    }
}
