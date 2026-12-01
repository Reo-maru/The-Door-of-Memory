# Demo2：目線と街の調整

対象：Assets/Scenes/demo2.unity。Scene/PrefabのYAMLは直接編集せず、DemoCitySetupのEditor APIから反映。

## 変更点

- PlaceSearchMover：検索地点と20m/40mリングの合計17点を一括で高さ照会。成功した有限値から最低面を求め、最低面+1m以内で検索地点に近い候補を選択。その表面+1.65m、水平向きに3秒で移動。
- 高さはWGS84楕円体基準。海抜0mや固定高度200mを地面として使用しない。取得失敗時は移動せず案内を表示。
- 検索の重複実行を防止。Places検索は20秒タイムアウト、高さ照会は30秒経過で移動とコルーチンを中止し案内。Cesiumには照会キャンセルAPIがないため、バックグラウンド照会終了まで再検索は抑止。リスタートは利用可能。
- 縮尺：CesiumGeoreferenceのTransform 2.55→1、TilesetのTransform 約0.392→1。緯度経度の1mとUnity内の1mを合わせる。カメラの地理座標を維持。
- カメラ：Near Clip 0.5→0.1、地上でのFar Clip 1000000→20000、FOV60。既存の動的クリップ調整は維持。
- SSE（Maximum Screen Space Error）48→16：近くの建物をより細かいタイルで描画。
- 同時タイルロード20→32。キャッシュはRAM16GB以上で1GiB、それ未満で512MiB。キャッシュ値は全メモリ使用量の上限ではない。
- Preload Siblings OFF：画面外の兄弟タイルの先読みを減らす。Preload Ancestors、Frustum/Fog CullingはON。
- Sceneビュー用追加ロードOFF：EditorでもGameカメラの表示を優先。Sceneビュー単独の探索をしたい場合はCesiumCameraManagerのUse Scene View Camera In Editorを戻す。
- 既存のライティング対応、時間帯・感情の演出、API設定は維持。
- DemoCameraInputSupport：CesiumCameraControllerが参照するEnhancedTouchを初期化。連続発生していた初期化例外を防ぐ。

## 適用・再適用

Playを停止して Tools > Memory Demo > Apply Eye Level and City Quality を実行し、シーン保存。
Undoでその設定操作を戻せる。別シーンから実行すると保存確認の後にDemo2を開く。
UI生成をやり直す必要はない。検索ボタンとApplyFromTextの既存接続も維持。

## 動作確認

Tools > Memory Demo > Validate Ground Selection で6ケースをチェック。
Demo2を再生し、場所を入力して検索。メニュー Test Kyoto Station in Play Mode でも京都駅への検索を実行できる。
移動完了時はConsoleに表面からの目線高さを出力する。

## 制約と調整

これは高さからの推定で、道路を意味的に識別する仕組みではない。大型建物の屋上、橋、崖、水面などでは周囲40mでも地面を選べない場合がある。
道路名・交差点名など屋外の場所で検索すると地上を選びやすい。Ground Search Radiusで探索範囲を調整できる。
建物内部のデータはなく、移動後に歩けるキャラクター用の地面追従・衝突制御は今回追加していない。
写真由来の3Dメッシュは地上近くで形が崩れることがある。SSEを下げても元の写真・形状以上の精細さにはならない。
SSE16は48より高品質だが、その分ロード量は増える。先読み削減・同時ロード・キャッシュで補う調整であり、すべての回線で高速化を保証するものではない。
キャッシュが効いている再訪と初回ロードを区別して評価すること。重いPCではSSE24、同時ロード20を目安に調整する。

参考：Cesium公式API https://cesium.com/learn/cesium-unity/ref-doc/classCesiumForUnity_1_1Cesium3DTileset.html
