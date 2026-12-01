Pichan：記憶の扉のナビゲーター用モデル
2026-11-10

指定されたPichan_Meshy_Blender_Working.blendを調べると、
38本の既存ボーンと全頂点のスキニングが含まれていました。
既存のリグを再利用し、未設定頂点・異常値・4本を超える影響を検査しました。
問題のある重みは検出されなかったため、自動ウェイトによる再割り当てはしていません。
元ファイルは変更していません。source_sha256で一致を確認しています。

今回追加したもの
・編集用コピー：Pichan_Navigator_Rigged.blend
・NavigatorIdle：腕を下ろした待機と小さな呼吸動作（4秒ループ）
・NavigatorTalk：読み上げ中の小さなうなずき・腕の動き（3秒ループ）
・Unity用FBX、4Kベースカラーテクスチャ、マテリアル、Animator、Prefab
・Demo2のDoor Navigator ControllerへのPrefab接続
・DoorNavigatorVoice.IsSpeakingに応じたIdle / Talk切替

Unityの配置先
Assets/Characters/PichanNavigator/Pichan_Navigator.prefab
Assets/Characters/PichanNavigator/Pichan_Navigator.fbx
シーン：Assets/Scenes/demo2.unity
バックアップ：Assets/Scenes/MemoryDemoBackups/demo2_BeforePichan.unity

Play時に、ドア横のNavigator Model Slotへ生成されます。
現実側で表示し、街へ入ると非表示、戻ると再表示する既存処理を使用します。
モデルの向き・位置・大きさはModel Slotで調整できます。身長は約1.60mです。
夜の街の照明がパススルー側の案内役を暗くしないよう、URP Unlitを使用しています。
元のBlender用PBR素材・高解像度画像は編集用blend内に保持しています。

メニュー（Tools > Memory Demo > Door）
・Setup Pichan Navigator Model：インポート・Prefab生成・Demo2への接続と保存
・Validate Pichan Navigator Model：ボーン・重み・参照を検証
・Render Pichan Rig Check：一時プレビューSceneで実メッシュ変形とAnimator切替を検証

検証内容
Blender：全身の重み、腕を下ろした姿勢、会話姿勢、膝を曲げた姿勢を検証。
Unity：インポート後の重みとbind pose、クリップによる実メッシュ変形、表示画像を確認。
rig_validation.jsonにBlender側の検証値を記録。
Unity_NavigatorIdle.png / Unity_NavigatorTalk.pngはUnityから描画した画像です。

範囲・制限
・UnityのGenericリグです。Humanoidへのリターゲット設定は行っていません。
・口パク、まばたき、独立した視線、5本指すべての独立操作は未実装です。
・会話の動きは発音ごとの口形状ではなく、音声再生中の全身ジェスチャーです。
・髪・衣服は元の一体メッシュと重みを維持。髪の物理揺れはありません。
・PC + Quest Link用。約25万三角形なので、Quest単体向けの軽量化は別途必要です。
・Quest実機での表示・処理速度と、Windowsマイク/TTSの実機連動は未確認です。

再生成スクリプト
Tools/PichanNavigator/inspect_model.py（読み取り検査）
Tools/PichanNavigator/prepare_navigator.py（作業コピー・FBX・アニメーション・画像生成）
Blender 5.0.1で実行。指定のソースを--disable-autoexecで開き、プロジェクトのルートを作業ディレクトリにします。
