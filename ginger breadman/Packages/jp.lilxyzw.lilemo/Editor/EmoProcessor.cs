using System;
using System.Collections.Generic;
using System.Linq;
using jp.lilxyzw.lilemo.runtime;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using static jp.lilxyzw.lilemo.AnimationExtension;

namespace jp.lilxyzw.lilemo
{
    public static partial class EmoProcessor
    {
        internal static AnimatorController Process(GameObject avatarRoot, EmoSettings settings, EditorCurveBinding? blinkBinding, Action<Emo, int> addMenu)
        {
            var emos = avatarRoot.GetComponentsInChildren<Emo>(true);
            var tracker = avatarRoot.GetComponentInChildren<EmoTracker>(true);
            var emptyClip = new AnimationClip{name = "Empty"};

            // 設定
            float dulation = 0.1f;
            if (settings)
            {
                dulation = settings.dulation;
            }
            else
            {
                dulation = 0.1f;
            }

            // コントローラー作成
            var controller = new AnimatorController { name = "lilEmo" };

            // パラメーター登録
            var parameters = new HashSet<(AnimatorControllerParameterType type, string parameter)>
            {
                (AnimatorControllerParameterType.Int, parameterNameLeft),
                (AnimatorControllerParameterType.Int, parameterNameRight),
                (AnimatorControllerParameterType.Int, parameterName),
                (AnimatorControllerParameterType.Bool, parameterNameDisableBlink),
                (AnimatorControllerParameterType.Bool, parameterNameDisableLip),
                (AnimatorControllerParameterType.Bool, parameterNameDisableEyeMove),
                (AnimatorControllerParameterType.Bool, parameterNameTrackEyeLid)
            };
            parameters.UnionWith(emos.SelectMany(e => e.customConditions).Select(c => (c.type, c.parameter)));
            if (tracker)
            {
                parameters.Add((AnimatorControllerParameterType.Float, "lilEmoEyeLidTrackWeight"));
                parameters.Add((AnimatorControllerParameterType.Float, parameterNameVRCFTEyeLid));
                parameters.Add((AnimatorControllerParameterType.Float, parameterNameVRCFTEyeLidLeft));
                parameters.Add((AnimatorControllerParameterType.Float, parameterNameVRCFTEyeLidRight));
                parameters.Add((AnimatorControllerParameterType.Bool, parameterNameFTBit0));
                parameters.Add((AnimatorControllerParameterType.Bool, parameterNameFTBit1));
                parameters.Add((AnimatorControllerParameterType.Bool, parameterNameFTBlinkActive));
                parameters.Add((AnimatorControllerParameterType.Float, parameterNameFTBlink));
                parameters.Add((AnimatorControllerParameterType.Float, parameterNameFTWinkLeft));
                parameters.Add((AnimatorControllerParameterType.Float, parameterNameFTWinkRight));
            }
            addParameter?.Invoke(avatarRoot, emos, parameters);
            foreach (var parameter in parameters.Distinct(p => p.parameter))
                controller.AddParameter(parameter.parameter, parameter.type);

            // メニュー、右手、左手それぞれのStateMachineを作成
            // メニュー、カスタム、右手、左手の順で優先
            var rootStateMachine = new AnimatorStateMachine { name = "lilEmo" };
            var menuStateMachine = rootStateMachine.AddStateMachine("Menu", rootStateMachine.entryPosition + new Vector3(200, 50, 0));
            var gestureRightStateMachine = rootStateMachine.AddStateMachine("GestureRight", rootStateMachine.entryPosition + new Vector3(200, 0, 0));
            var gestureLeftStateMachine = rootStateMachine.AddStateMachine("GestureLeft", rootStateMachine.entryPosition + new Vector3(200, -50, 0));

            var enterMenu = MakeCondition(AnimatorConditionMode.NotEqual, 0, parameterName);
            var enterRight = MakeCondition(AnimatorConditionMode.NotEqual, 0, parameterNameRight);
            var enterLeft = MakeCondition(AnimatorConditionMode.NotEqual, 0, parameterNameLeft);
            var exitMenu = new[] { MakeInvertedCondition(enterMenu) };
            var exitRight = new[] { MakeInvertedCondition(enterRight), enterMenu };
            var exitLeft = new[] { MakeInvertedCondition(enterLeft), enterMenu, enterRight };

            // アニメーション変換
            ConvertToClips(emos, avatarRoot, addMenu, (e,c,i) => menuStateMachine.AddClipToStateMachine(e, c, parameterName, i, emos.Length + 1, dulation, rootStateMachine, exitMenu), out var clipDefault, out var clips, out var gesturesLeft, out var gesturesRight);

            // Gestureによる操作
            for (int i = 1; i < 8; i++)
            {
                {
                    var clip = gesturesLeft[i].clip;
                    var emo = gesturesLeft[i].emo;
                    if (!clip) clip = clipDefault;
                    gestureLeftStateMachine.AddClipToStateMachine(emo, clip, parameterNameLeft, i, 8, dulation, rootStateMachine, exitLeft);
                }
                {
                    var clip = gesturesRight[i].clip;
                    var emo = gesturesRight[i].emo;
                    if (!clip) clip = clipDefault;
                    gestureRightStateMachine.AddClipToStateMachine(emo, clip, parameterNameRight, i, 8, dulation, rootStateMachine, exitRight);
                }
            }

            // とりあえずIdleのStateを登録
            var idleState = rootStateMachine.AddState(clipDefault.name, rootStateMachine.entryPosition + new Vector3(200, -100, 0));

            // メニュー操作最優先
            rootStateMachine.AddEntryTransition(menuStateMachine).conditions = new[] { enterMenu };

            // 次にカスタム
            var info = new AnimatorControllerInfo{

                rootStateMachine = rootStateMachine,
                menuStateMachine = menuStateMachine,
                gestureRightStateMachine = gestureRightStateMachine,
                gestureLeftStateMachine = gestureLeftStateMachine,
                enterMenu = enterMenu,
                enterRight = enterRight,
                enterLeft = enterLeft,
                exitMenu = exitMenu,
                exitRight = exitRight,
                exitLeft = exitLeft,
                idleState = idleState,
                dulation = dulation,
                customStateIndex = 0
            };

            foreach (var emo in emos)
            {
                // カスタムパラメーターによる遷移
                var clip = clips[emo];
                AddCustomConditionState(emo, clip, emo.customConditions, info);
                addCustomStates?.Invoke(avatarRoot, emo, clip, info);
                foreach (var conditions in getCustomStateConditions?.Invoke(avatarRoot, emo))
                    AddCustomConditionState(emo, clip, conditions, info);
            }

            // 次にGesture
            rootStateMachine.AddEntryTransition(gestureRightStateMachine).conditions = new[] { enterRight };
            rootStateMachine.AddEntryTransition(gestureLeftStateMachine).conditions = new[] { enterLeft };

            // 最後にIdle
            idleState.motion = clipDefault;
            rootStateMachine.defaultState = idleState;
            rootStateMachine.AddEntryTransition(idleState);
            idleState.AddExitTransition().conditions = new[] { enterMenu };
            idleState.AddExitTransition().conditions = new[] { enterRight };
            idleState.AddExitTransition().conditions = new[] { enterLeft };
            #if LIL_VRCSDK3A
            VRChatModule.SetTracking(idleState, false, false, false, parameterNameDisableBlink, parameterNameDisableLip, parameterNameDisableEyeMove);
            #endif
            menuStateMachine.AddClipToStateMachine(null, clipDefault, parameterName, 1, emos.Length + 1, dulation, rootStateMachine, exitMenu);

            rootStateMachine.AddStateMachineExitTransitionOR(menuStateMachine, exitMenu);
            rootStateMachine.AddStateMachineExitTransitionOR(gestureRightStateMachine, exitRight);
            rootStateMachine.AddStateMachineExitTransitionOR(gestureLeftStateMachine, exitLeft);

            // AnimatorControllerに追加
            controller.AddLayer(new AnimatorControllerLayer
            {
                blendingMode = AnimatorLayerBlendingMode.Override,
                defaultWeight = 1,
                name = "lilEmo",
                stateMachine = rootStateMachine
            });

            // まばたきレイヤー
            {
                var blinkStateMachine = new AnimatorStateMachine { name = "lilEmoBlink" };
                var enableState = blinkStateMachine.AddState("Enable", blinkStateMachine.entryPosition + new Vector3(200, 0, 0));
                var disableState = blinkStateMachine.AddState("Disable", blinkStateMachine.entryPosition + new Vector3(500, 0, 0));
                blinkStateMachine.defaultState = enableState;

                // 表情のまばたきオフまたはアイトラが有効ならオフにする
                enableState.AddTransition(disableState, 0f, MakeCondition(AnimatorConditionMode.If, 0, parameterNameDisableBlink));
                enableState.AddTransition(disableState, 0f, MakeCondition(AnimatorConditionMode.If, 0, parameterNameTrackEyeLid));
                disableState.AddTransition(enableState, 0f, MakeCondition(AnimatorConditionMode.IfNot, 0, parameterNameDisableBlink), MakeCondition(AnimatorConditionMode.IfNot, 0, parameterNameTrackEyeLid));

                var bindings = new List<EditorCurveBinding>();
                var disableCurves = new List<AnimationCurve>();
                var enableCurves = new List<AnimationCurve>();

                if (blinkBinding is EditorCurveBinding blinkBinding2 && ObjHelper.TryGetRendererAndMeshWithBlendshape(AnimationUtility.GetAnimatedObject(avatarRoot, blinkBinding2), out var face, out var faceMesh))
                {
                    var index = faceMesh.GetBlendShapeIndex(blinkBinding2.propertyName["blendShape.".Length..]);
                    if (index != -1)
                    {
                        bindings.Add(blinkBinding2);
                        var weight = faceMesh.GetBlendShapeFrameWeight(index, faceMesh.GetBlendShapeFrameCount(index) - 1);
                        disableCurves.Add(MakeZeroFrameCurve(0));
                        var enableCurve = new AnimationCurve();
                        enableCurve.AddKey(new(0f, 0, 1f, 1f));
                        enableCurve.AddKey(new(1f, 0, 1f, 1f));
                        enableCurve.AddKey(new(1.05f, weight, 1f, 1f));
                        enableCurve.AddKey(new(1.1f, weight, 1f, 1f));
                        enableCurve.AddKey(new(1.2f, 0, 1f, 1f));
                        enableCurve.AddKey(new(5f, 0, 1f, 1f));
                        enableCurves.Add(enableCurve);
                    }
                }

                var enableBlinkClip = MakeClip("Enable", bindings.ToArray(), enableCurves.ToArray());
                var disableBlinkClip = MakeClip("Disable", bindings.ToArray(), disableCurves.ToArray());
                var setting = AnimationUtility.GetAnimationClipSettings(enableBlinkClip);
                setting.loopTime = true;
                AnimationUtility.SetAnimationClipSettings(enableBlinkClip, setting);
                enableState.motion = enableBlinkClip;
                disableState.motion = disableBlinkClip;

                controller.AddLayer(new AnimatorControllerLayer
                {
                    blendingMode = AnimatorLayerBlendingMode.Override,
                    defaultWeight = 1,
                    name = "lilEmoBlink",
                    stateMachine = blinkStateMachine
                });
            }

            #if LIL_VRCSDK3A
            // フェイストラッキング同期パラメーター設定レイヤー
            if (tracker)
            {
                var blinkTrackerStateMachine = new AnimatorStateMachine { name = "lilEmoFaceTrackingEncode" };

                // 00: 通常まばたき
                var blinkState = blinkTrackerStateMachine.AddState("Disable", blinkTrackerStateMachine.entryPosition + new Vector3(200, 0, 0));
                blinkState.motion = emptyClip;
                VRChatModule.AddSetDriver(blinkState, true, (parameterNameFTBit1, 0), (parameterNameFTBit0, 0));
                blinkTrackerStateMachine.defaultState = blinkState;

                // 01: フェイストラッキングまばたき
                var trackState = blinkTrackerStateMachine.AddState("Track", blinkTrackerStateMachine.entryPosition + new Vector3(500, 0, 0));
                trackState.motion = emptyClip;
                VRChatModule.AddSetDriver(trackState, true, (parameterNameFTBit1, 0), (parameterNameFTBit0, 1));

                // 10: 左ウィンク
                var winkLeftState = blinkTrackerStateMachine.AddState("Wink Left", blinkTrackerStateMachine.entryPosition + new Vector3(500, 50, 0));
                winkLeftState.motion = emptyClip;
                VRChatModule.AddSetDriver(winkLeftState, true, (parameterNameFTBit1, 1), (parameterNameFTBit0, 0));

                // 11: 右ウィンク
                var winkRightState = blinkTrackerStateMachine.AddState("Wink Right", blinkTrackerStateMachine.entryPosition + new Vector3(500, -50, 0));
                winkRightState.motion = emptyClip;
                VRChatModule.AddSetDriver(winkRightState, true, (parameterNameFTBit1, 1), (parameterNameFTBit0, 1));

                // アイトラ有効時かつまばたき有効時: オフ => フェイストラッキングまばたき
                blinkState.AddTransition(trackState, 0f, MakeCondition(AnimatorConditionMode.IfNot, 0, parameterNameDisableBlink), MakeCondition(AnimatorConditionMode.If, 0, parameterNameFTBlinkActive));

                // アイトラ無効時: 全フェイストラッキングState => オフ
                trackState.AddTransition(blinkState, 0f, MakeCondition(AnimatorConditionMode.IfNot, 0, parameterNameFTBlinkActive));
                winkLeftState.AddTransition(blinkState, 0f, MakeCondition(AnimatorConditionMode.IfNot, 0, parameterNameFTBlinkActive));
                winkRightState.AddTransition(blinkState, 0f, MakeCondition(AnimatorConditionMode.IfNot, 0, parameterNameFTBlinkActive));

                // まばたき無効時: 全フェイストラッキングState => オフ
                trackState.AddTransition(blinkState, 0f, MakeCondition(AnimatorConditionMode.If, 0, parameterNameDisableBlink));
                winkLeftState.AddTransition(blinkState, 0f, MakeCondition(AnimatorConditionMode.If, 0, parameterNameDisableBlink));
                winkRightState.AddTransition(blinkState, 0f, MakeCondition(AnimatorConditionMode.If, 0, parameterNameDisableBlink));

                // 左目閉じ: フェイストラッキングまばたき => 左ウィンク
                trackState.AddTransition(winkLeftState, 0f, MakeCondition(AnimatorConditionMode.Less, 0.1f, parameterNameVRCFTEyeLidLeft), MakeCondition(AnimatorConditionMode.Greater, 0.7f, parameterNameVRCFTEyeLidRight));
                winkLeftState.AddTransition(trackState, 0f, MakeCondition(AnimatorConditionMode.Greater, 0.1f, parameterNameVRCFTEyeLidLeft));
                winkLeftState.AddTransition(trackState, 0f, MakeCondition(AnimatorConditionMode.Less, 0.7f, parameterNameVRCFTEyeLidRight));

                // 右目閉じ: フェイストラッキングまばたき => 右ウィンク
                trackState.AddTransition(winkRightState, 0f, MakeCondition(AnimatorConditionMode.Less, 0.1f, parameterNameVRCFTEyeLidRight), MakeCondition(AnimatorConditionMode.Greater, 0.7f, parameterNameVRCFTEyeLidLeft));
                winkRightState.AddTransition(trackState, 0f, MakeCondition(AnimatorConditionMode.Greater, 0.1f, parameterNameVRCFTEyeLidRight));
                winkRightState.AddTransition(trackState, 0f, MakeCondition(AnimatorConditionMode.Less, 0.7f, parameterNameVRCFTEyeLidLeft));

                controller.AddLayer(new AnimatorControllerLayer
                {
                    blendingMode = AnimatorLayerBlendingMode.Override,
                    defaultWeight = 1,
                    name = "lilEmoFaceTrackingEncode",
                    stateMachine = blinkTrackerStateMachine
                });
            }

            // フェイストラッキング非同期パラメーター設定レイヤー
            // 全Stateを相互に遷移させるのでAnyStateで
            if (tracker)
            {
                var blinkTrackerStateMachine = new AnimatorStateMachine { name = "lilEmoFaceTrackingDecode" };

                AnimatorState AddState(AnimatorStateMachine machine, string name, Vector3 position, int[] bits, float blinkActive, float blink, float winkLeft, float winkRight)
                {
                    var state = machine.AddState(name, machine.anyStatePosition + position);
                    VRChatModule.AddSetDriver(state, false, (parameterNameTrackEyeLid, blinkActive), (parameterNameFTBlink, blink), (parameterNameFTWinkLeft, winkLeft), (parameterNameFTWinkRight, winkRight));
                    machine.AddAnyTransition(state, 0f,
                        MakeCondition(bits[0] != 0 ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0, parameterNameFTBit1),
                        MakeCondition(bits[1] != 0 ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0, parameterNameFTBit0)
                    );
                    state.motion = emptyClip;
                    return state;
                }

                // 00: 通常まばたき
                blinkTrackerStateMachine.defaultState = AddState(blinkTrackerStateMachine, "Blink", new Vector3(200, -75, 0), new[]{0,0}, 0, 0, 0, 0);

                // 01: フェイストラッキングまばたき
                AddState(blinkTrackerStateMachine, "Track", new Vector3(200, -25, 0), new[]{0,1}, 1, 1, 0, 0);

                // 10: 左ウィンク
                AddState(blinkTrackerStateMachine, "Wink Left", new Vector3(200, 25, 0), new[]{1,0}, 1, 0, 1, 0);

                // 11: 右ウィンク
                AddState(blinkTrackerStateMachine, "Wink Right", new Vector3(200, 75, 0), new[]{1,1}, 1, 0, 0, 1);

                controller.AddLayer(new AnimatorControllerLayer
                {
                    blendingMode = AnimatorLayerBlendingMode.Override,
                    defaultWeight = 1,
                    name = "lilEmoFaceTrackingDecode",
                    stateMachine = blinkTrackerStateMachine
                });
            }

            // フェイストラッキングまばたき
            if (tracker)
            {
                var blinkStateMachine = new AnimatorStateMachine { name = "lilEmoEyeLidTrack" };

                // DBT用パラメーター 1固定
                var tempParameters = controller.parameters;
                for (int i = 0; i < tempParameters.Length; i++)
                {
                    if (tempParameters[i].name != "lilEmoEyeLidTrackWeight") continue;
                    tempParameters[i].defaultFloat = 1;
                }
                controller.parameters = tempParameters;

                // ルートのDBT
                var tree = new BlendTree();
                tree.name = "Track";
                tree.blendType = BlendTreeType.Direct;
                tree.blendParameter = "lilEmoEyeLidTrackWeight";

                if (ObjHelper.TryGetRendererAndMeshWithBlendshape(tracker.skinnedMeshRenderer, out var renderer, out var mesh))
                {
                    var leftIndex = mesh.GetBlendShapeIndex(tracker.blinkLeft);
                    var rightIndex = mesh.GetBlendShapeIndex(tracker.blinkRight);
                    var leftSurpriseIndex = mesh.GetBlendShapeIndex(tracker.surpriseLeft);
                    var rightSurpriseIndex = mesh.GetBlendShapeIndex(tracker.surpriseRight);

                    // アニメーション生成
                    var bindings = new List<EditorCurveBinding>();
                    var closeCurves = new List<AnimationCurve>();
                    var openCurves = new List<AnimationCurve>();
                    var surpriseCurves = new List<AnimationCurve>();
                    var winkLeftCurves = new List<AnimationCurve>();
                    var winkRightCurves = new List<AnimationCurve>();
                    if (leftIndex != -1)
                    {
                        bindings.Add(EditorCurveBinding.FloatCurve(renderer.GetPathInAvatarFast(), typeof(SkinnedMeshRenderer), $"blendShape.{tracker.blinkLeft}"));
                        closeCurves.Add(MakeZeroFrameCurve(mesh.GetBlendShapeFrameWeight(leftIndex, mesh.GetBlendShapeFrameCount(leftIndex) - 1)));
                        openCurves.Add(MakeZeroFrameCurve(0));
                        surpriseCurves.Add(MakeZeroFrameCurve(0));
                        winkLeftCurves.Add(MakeZeroFrameCurve(mesh.GetBlendShapeFrameWeight(leftIndex, mesh.GetBlendShapeFrameCount(leftIndex) - 1)));
                        winkRightCurves.Add(MakeZeroFrameCurve(0));
                    }
                    if (rightIndex != -1)
                    {
                        bindings.Add(EditorCurveBinding.FloatCurve(renderer.GetPathInAvatarFast(), typeof(SkinnedMeshRenderer), $"blendShape.{tracker.blinkRight}"));
                        closeCurves.Add(MakeZeroFrameCurve(mesh.GetBlendShapeFrameWeight(rightIndex, mesh.GetBlendShapeFrameCount(rightIndex) - 1)));
                        openCurves.Add(MakeZeroFrameCurve(0));
                        surpriseCurves.Add(MakeZeroFrameCurve(0));
                        winkLeftCurves.Add(MakeZeroFrameCurve(0));
                        winkRightCurves.Add(MakeZeroFrameCurve(mesh.GetBlendShapeFrameWeight(rightIndex, mesh.GetBlendShapeFrameCount(rightIndex) - 1)));
                    }
                    if (leftSurpriseIndex != -1)
                    {
                        bindings.Add(EditorCurveBinding.FloatCurve(renderer.GetPathInAvatarFast(), typeof(SkinnedMeshRenderer), $"blendShape.{tracker.surpriseLeft}"));
                        closeCurves.Add(MakeZeroFrameCurve(0));
                        openCurves.Add(MakeZeroFrameCurve(0));
                        surpriseCurves.Add(MakeZeroFrameCurve(mesh.GetBlendShapeFrameWeight(leftSurpriseIndex, mesh.GetBlendShapeFrameCount(leftSurpriseIndex) - 1)));
                        winkLeftCurves.Add(MakeZeroFrameCurve(0));
                        winkRightCurves.Add(MakeZeroFrameCurve(0));
                    }
                    if (rightSurpriseIndex != -1)
                    {
                        bindings.Add(EditorCurveBinding.FloatCurve(renderer.GetPathInAvatarFast(), typeof(SkinnedMeshRenderer), $"blendShape.{tracker.surpriseRight}"));
                        closeCurves.Add(MakeZeroFrameCurve(0));
                        openCurves.Add(MakeZeroFrameCurve(0));
                        surpriseCurves.Add(MakeZeroFrameCurve(mesh.GetBlendShapeFrameWeight(rightSurpriseIndex, mesh.GetBlendShapeFrameCount(rightSurpriseIndex) - 1)));
                        winkLeftCurves.Add(MakeZeroFrameCurve(0));
                        winkRightCurves.Add(MakeZeroFrameCurve(0));
                    }
                    var closeClip = MakeClip("Close", bindings.ToArray(), closeCurves.ToArray());
                    var openClip = MakeClip("Open", bindings.ToArray(), openCurves.ToArray());
                    var surpriseClip = MakeClip("Surprise", bindings.ToArray(), surpriseCurves.ToArray());
                    var winkLeftClip = MakeClip("Wink Left", bindings.ToArray(), winkLeftCurves.ToArray());
                    var winkRightClip = MakeClip("Wink Right", bindings.ToArray(), winkRightCurves.ToArray());

                    // まばたき
                    {
                        var blinkTree = tree.CreateBlendTreeChild(1);
                        blinkTree.name = "Blink";
                        blinkTree.blendParameter = parameterNameFTBlink;
                        blinkTree.blendType = BlendTreeType.Simple1D;
                        blinkTree.AddChild(openClip);

                        var blinkBlend = blinkTree.CreateBlendTreeChild(1);
                        blinkBlend.name = "BlinkBlend";
                        blinkBlend.blendParameter = parameterNameVRCFTEyeLid;
                        blinkBlend.blendType = BlendTreeType.Simple1D;
                        blinkBlend.AddChild(closeClip); // 1で開くのでOpenがあと
                        blinkBlend.AddChild(openClip);
                        blinkBlend.AddChild(surpriseClip);
                        blinkBlend.useAutomaticThresholds = false;
                        blinkBlend.minThreshold = 0.1f;
                        blinkBlend.maxThreshold = 1f;
                        var treeChildren = blinkBlend.children;
                        treeChildren[0].threshold = 0.1f;
                        treeChildren[1].threshold = 0.75f;
                        treeChildren[2].threshold = 1f;
                        blinkBlend.children = treeChildren;
                    }
                    // 左ウィンク
                    {
                        var blinkTree = tree.CreateBlendTreeChild(1);
                        blinkTree.name = "Wink Left";
                        blinkTree.blendParameter = parameterNameFTWinkLeft;
                        blinkTree.blendType = BlendTreeType.Simple1D;
                        blinkTree.AddChild(openClip);
                        blinkTree.AddChild(winkLeftClip);
                    }
                    // 右ウィンク
                    {
                        var blinkTree = tree.CreateBlendTreeChild(1);
                        blinkTree.name = "Wink Right";
                        blinkTree.blendParameter = parameterNameFTWinkRight;
                        blinkTree.blendType = BlendTreeType.Simple1D;
                        blinkTree.AddChild(openClip);
                        blinkTree.AddChild(winkRightClip);
                    }
                }

                var children = tree.children;
                for (int i = 0; i < children.Length; i++)
                {
                    children[i].directBlendParameter = "lilEmoEyeLidTrackWeight";
                }
                tree.children = children;

                var state = blinkStateMachine.AddState("lilEmoEyeLidTrack", blinkStateMachine.entryPosition + new Vector3(200, 0, 0));
                state.motion = tree;
                blinkStateMachine.defaultState = state;

                controller.AddLayer(new AnimatorControllerLayer
                {
                    blendingMode = AnimatorLayerBlendingMode.Override,
                    defaultWeight = 1,
                    name = "lilEmoEyeLidTrack",
                    stateMachine = blinkStateMachine
                });
            }
            #endif

            return controller;
        }

        private static void ConvertToClips(
            Emo[] emos,
            GameObject avatarRoot,
            Action<Emo, int> addMenu, Action<Emo, AnimationClip, int> otherAction,
            out AnimationClip clipDefault,
            out Dictionary<Emo, AnimationClip> clips,
            out (AnimationClip clip, Emo emo)[] gesturesLeft,
            out (AnimationClip clip, Emo emo)[] gesturesRight
        )
        {
            // アニメーションされるBlendShapeと初期値を取得
            var defaultValues = new Dictionary<(string path, string propertyName, Type type), (EditorCurveBinding binding, float value)>();
            var clipBindings = new Dictionary<AnimationClip, EditorCurveBinding[]>();
            foreach (var emo in emos)
            {
                GetDefaults(avatarRoot, emo, defaultValues, clipBindings);
                getDefaults?.Invoke(avatarRoot, emo, defaultValues);
            }

            // デフォルト表情
            clipDefault = MakeClip("Neutral", defaultValues.Select(kv => kv.Value.binding).ToArray(), defaultValues.Select(kv => MakeZeroFrameCurve(kv.Value.value)).ToArray());

            // アニメーション生成、メニュー登録
            addMenu?.Invoke(null, 1); // Idleのメニューを最初に
            gesturesLeft = new (AnimationClip clip, Emo emo)[8];
            gesturesRight = new (AnimationClip clip, Emo emo)[8];
            var gestureDuplicates = new HashSet<Emo>();
            clips = new Dictionary<Emo, AnimationClip>();
            int menuIndex = 2;
            foreach (var emo in emos)
            {
                var bindings = new List<EditorCurveBinding>();
                var curves = new List<AnimationCurve>();
                if (emo.clip)
                {
                    bindings.AddRange(clipBindings[emo.clip]);
                    curves.AddRange(clipBindings[emo.clip].Select(b => AnimationUtility.GetEditorCurve(emo.clip, b)));
                }

                foreach (var kv in defaultValues)
                {
                    if (bindings.Any(b => b.path == kv.Key.path && b.propertyName == kv.Key.propertyName)) continue;
                    bindings.Add(kv.Value.binding);

                    if (kv.Key.type == typeof(SkinnedMeshRenderer) && emo.shapes.FirstOrDefault(s => s.renderer.GetPathInAvatarFast() == kv.Key.path)?.keys.FirstOrDefault(k => $"blendShape.{k.blendshape}" == kv.Key.propertyName) is EmoKey key) curves.Add(MakeZeroFrameCurve(key.value));
                    else
                    {
                        bool isAdded = false;
                        setCurves?.Invoke(avatarRoot, emo, kv, curves, ref isAdded);
                        if (!isAdded) curves.Add(MakeZeroFrameCurve(kv.Value.value));
                    }
                }

                var clip = MakeClip(emo.gameObject.name, bindings.ToArray(), curves.ToArray());
                if (emo.clip) AnimationUtility.SetAnimationClipSettings(clip, AnimationUtility.GetAnimationClipSettings(emo.clip));

                var gestureIndex = (int)emo.gesture;
                if (gestureIndex > 0)
                {
                    if (emo.hand == EmoHand.Any || emo.hand == EmoHand.Left)
                    {
                        if (gesturesLeft[gestureIndex].emo)
                        {
                            gestureDuplicates.Add(gesturesLeft[gestureIndex].emo);
                            gestureDuplicates.Add(emo);
                        }
                        gesturesLeft[gestureIndex] = (clip, emo);
                    }
                    if (emo.hand == EmoHand.Any || emo.hand == EmoHand.Right)
                    {
                        if (gesturesRight[gestureIndex].emo)
                        {
                            gestureDuplicates.Add(gesturesRight[gestureIndex].emo);
                            gestureDuplicates.Add(emo);
                        }
                        gesturesRight[gestureIndex] = (clip, emo);
                    }
                }

                otherAction?.Invoke(emo, clip, menuIndex);
                clips[emo] = clip;
                addMenu?.Invoke(emo, menuIndex);

                menuIndex++;
            }

            if (gestureDuplicates.Any()) Warn("There are overlapping gesture settings.", gestureDuplicates);
        }

        private static void GetDefaults(GameObject avatarRoot, Emo emo, Dictionary<(string path, string propertyName, Type type), (EditorCurveBinding binding, float value)> defaultValues, Dictionary<AnimationClip, EditorCurveBinding[]> clipBindings)
        {
            if (emo.clip) foreach (var binding in clipBindings[emo.clip] = AnimationUtility.GetCurveBindings(emo.clip)) AddDefaultValueByBinding(avatarRoot, defaultValues, binding);

            foreach (var shape in emo.shapes)
            {
                if (!ObjHelper.TryGetRendererAndMeshWithBlendshape(shape.renderer, out var renderer, out var mesh)) continue;
                foreach (var key in shape.keys) AddDefaultValueByBinding(avatarRoot, defaultValues, EditorCurveBinding.FloatCurve(renderer.GetPathInAvatarFast(), typeof(SkinnedMeshRenderer), $"blendShape.{key.blendshape}"), shape.renderer);
            }
        }

        private static void Error(string key, params object[] args) => Report(nadena.dev.ndmf.ErrorSeverity.Error, key, args);
        private static void Warn(string key, params object[] args) => Report(nadena.dev.ndmf.ErrorSeverity.NonFatal, key, args);
        private static void Report(nadena.dev.ndmf.ErrorSeverity severity, string key, params object[] args)
        {
            var list = L10n.GetLanguages().Select(code => (code, (Func<string, string>)(key => L10n.L(key, code)))).ToList();
            var localizer = new nadena.dev.ndmf.localization.Localizer("en-US", () => list);
            nadena.dev.ndmf.ErrorReport.ReportError(localizer, severity, key, args);
        }
    }
}
