# Demo2：記憶の扉 PCデモUI

対象は `Assets/Scenes/demo2.unity`（ファイル名は小文字）です。
UI生成時点では既存4スクリプトを変更していません。その後、PlaceSearchMoverに目線調整とMemory Guide用通知を追加しました。Scene / PrefabのYAMLを直接編集せず、Unity Editor APIで生成します。

## PLATEAU版への切り替え（2026-10-30）

Demo2には、渋谷周辺を体験するPLATEAU版を追加しました。建物は渋谷区2025年度のテクスチャ付きLOD2、地形はPLATEAU-Terrain、地面の航空写真は国土地理院の全国最新写真です。既存のCesiumで配信データを読み込むため、PLATEAU SDKの追加インストールは不要です。インターネット接続が必要です。

1. `Assets/Scenes/demo2.unity`を開きます。
2. Playを停止し、`Tools > Memory Demo > PLATEAU > Use Shibuya PLATEAU`を実行します。初回はバックアップを作り、設定後にDemo2を保存します。追加済みのオブジェクトは再利用します。
3. Playし、場所に「渋谷スクランブル交差点」、記憶に「夜に友達と歩いた懐かしい思い出」などを入力して「記憶の場所へ行く」を押します。
4. 元のGoogle版へ戻す場合はPlayを停止し、同じメニュー内の`Restore Google City`を実行します。

この版の検索移動範囲はスクランブル交差点付近（139.7005, 35.6595）から約750m以内です。行政界や建物データの完全な収録範囲を表すものではありません。範囲外の検索は案内を表示して移動を中止します。場所名から緯度経度を調べる既存のGoogle Places APIは引き続き使用します。街の3D表示にはGoogle Photorealistic 3D Tilesを使用しません。

追加・変更したファイル：

- `Assets/Scripts/PlateauDemoSource.cs`：PLATEAUの参照、元のGoogle設定への復元用参照、デモ範囲の判定。
- `Assets/Editor/PlateauDemoBuilder.cs`：Unity Editor APIによる追加・切り替え・保存・検証。SceneやPrefabのYAMLを直接編集しません。
- `Assets/Scripts/PlaceSearchMover.cs`：PLATEAU版の範囲外移動を防止。高さは建物ではなく地形から取得し、その上1.65mへ移動します。
- `Assets/Scripts/DemoFlowController.cs`：建物と地形の両方が視野に表示されるまで待機。Google版では従来どおり単一Tilesetを監視します。
- `Assets/Editor/MemoryStreetlightBuilder.cs`：昼夜切り替え検証が実際のPlayフレームを待つよう調整。街灯の実行時処理は変更していません。

検索ボタンの既存OnClick（`MemoryTextInterpreter.ApplyFromText()`、`PlaceSearchMover.SearchAndMove()`）は維持します。街灯と近景モデルも、切り替え先の地形を参照します。データ由来の看板や壁の写真は元の解像度に制限され、LOD2への切り替えで写真自体のぼけがなくなるわけではありません。地形の高さは道路上面や建物の床を厳密に表すものではないため、体験地点を確認して使用してください。

初回のシーンバックアップは`Assets/Scenes/MemoryDemoBackups/demo2_BeforePlateau.unity`です。同名ファイルがある場合は連番になります。変更前のコードは`Docs/Backups/BeforePlateau/`に保存しています。元のAPIキーやGoogle Tilesetの設定値は変更していません。

地面写真のPLATEAU XYZ配信を直接使うと、低ズームや収録範囲外の404が多数発生したため、国土地理院配信へ変更しています。写真の最小レベルを10にすると広域地形へ多数の画像を要求するため、最小2・最大18に設定します。これは街全体の生成時間を保証するものではありません。

2026-10-30のUnity Editor実機確認では、夕方と夜の検索移動、1.65mの目線、到着後約3秒での表示準備判定、案内後の幕の解除、カメラとボタンの復帰を確認しました。街灯6本と近景4個が配置され、昼消灯・夜再点灯も成功しています。初期の広域地形読み込みでは国土地理院の日本国外の写真タイル2件（z=2、y=3）が404になりましたが、渋谷の表示まで完了しました。通信エラーが一切出ないことや、別地点の表示品質を保証する確認ではありません。

データの参照先：[PLATEAU 3D Tiles](https://docs.plateauview.mlit.go.jp/datasets/3d-tiles/)、[PLATEAU Terrain](https://docs.plateauview.mlit.go.jp/datasets/terrain/)、[地理院タイル一覧](https://maps.gsi.go.jp/development/ichiran.html)。画面右下に出典を表示します。

## ファイルの配置と役割

### PLATEAUのテクスチャ調整（2026-10-30）

`Assets/Scripts/PlateauTextureAppearance.cs`を建物のTilesetへ追加しました。読み込んだ建物だけに、金属度の上限0.05・粗さの下限0.8を適用して白い反射を抑えます。壁面写真は異方性フィルタ8、ミップバイアス-0.25で斜め方向のぼけを軽減します。元画像、UV、地形、近景モデルのマテリアルは変更しません。

`MemoryMoodController`はこの補正が有効なPLATEAU版だけ、負の彩度補正を元の40%に緩め、コントラストを少し上げます。Lonelyなら彩度-35から-14、Nostalgicなら-15から-6になります。時間帯・色温度・周辺減光は維持します。Google版へ戻すと従来の感情設定になります。

設定用Editorスクリプトは`Assets/Editor/PlateauTextureBuilder.cs`です。再設定はPlay停止中に`Tools > Memory Demo > PLATEAU > Improve Texture Appearance`を実行します。街が表示されたPlay中に`Compare Texture Before After in Play Mode`を実行すると、同じ視点のまま補正前・補正後を比較できます。比較は実行中だけの変更で、Play終了後は保存済みの補正あり設定へ戻ります。実行中の補正を無効にすると、材質とフィルタの元の値へ復元します。

元のPLATEAU写真そのものが低彩度・低解像度の部分や、画像のない白い壁面は、この補正で新しい細部が増えるわけではありません。初回調整前のシーンは`Assets/Scenes/MemoryDemoBackups/demo2_BeforeTextureTuning.unity`、コードは`Docs/Backups/BeforePlateauTextureTuning/`に保存しています。

### 基本UI

- `Assets/Scripts/MemoryGameManager.cs`：取得数、3個取得時の完了表示、シーン再ロードによるリスタート。
- `Assets/Scripts/MemoryFragment.cs`：3Dトリガーで取得するかけら。同じかけらの二重取得を防止。
- `Assets/Editor/DemoUIBuilder.cs`：メニューからUI生成。必ずEditorフォルダー内へ配置。

## ワンクリック生成

1. Unityのコンパイル完了を待ち、Play Modeを停止します。
2. `Tools > Memory Demo > Build PC Demo UI` を選択します。
3. Demo2以外を開いていた場合は、未保存変更の保存確認後にDemo2を開きます。
4. `MemoryDemoUI` が生成されたら、Cmd+S / Ctrl+Sで保存します。
5. Gameビューを1920×1080または16:9にしてPlayします。

生成済みなら再実行しても増殖しません。生成直後のUndoでUI生成・参照変更・旧UI非表示をまとめて取り消せます。
再生成はUndoで戻した後に行ってください。生成ルートだけ削除すると既存スクリプトの参照が失われます。

Demo2にある複数のPlaceSearchMoverから、有効かつFly To Controller設定済みのものを1個選びます。
候補が複数なら勝手に選ばずConsoleにエラーを表示します。APIキー、Cesium、演出の参照は変更しません。
既存の入力欄・ステータス・対象メソッドを呼ぶボタンは削除せず非表示にし、UI参照を生成したUIへ接続します。

## 自動接続と表示

検索ボタンのOnClickには、MemoryTextInterpreter.ApplyFromText()とPlaceSearchMover.SearchAndMove()を永続接続します。
検索結果のStatusTextと解析結果のInterpretationTextを分け、相互の上書きを防ぎます。
場所が空の場合のメッセージは既存SearchAndMoveの処理を使用します。解析処理は検索の成功・失敗とは独立して実行されます。

CanvasはScreen Space Overlay、Canvas Scalerは1920×1080基準、Matchは0.5です。
背景、ラベル、カウンター、完了表示はRaycast TargetをOFFにしています。
入力欄とボタンの背景だけONで、操作領域は重なりません。
既存EventSystemを再利用し、存在しなければ現在の入力方式に合わせて生成します。
有効なEventSystemが複数ある場合やPC用Input Moduleがない場合はConsoleに説明を出して停止します。
日本語は既存の `Assets/Fonts/NotoSansJP-Medium SDF.asset` を使用します。
入力した文字が□になる場合は、そのTMPフォントの文字収録範囲／Dynamic設定を確認してください。

## かけらを3個置く

UI生成とは別に、取得物を体験ルート上へ配置します。Cesium上の適切な配置場所は作品に合わせて選んでください。

1. Demo2で `GameObject > 3D Object > Sphere` を作り、MemoryFragmentをAdd Componentします。
2. Sphere ColliderのIs TriggerをONにします。
3. Rigidbodyを追加し、Use GravityをOFF、Is KinematicをONにします。
4. Game ManagerにHierarchyのMemoryDemoUIをドラッグします。
5. Collector Rootに操作するプレイヤーのルートをドラッグします。未設定なら親を含めてPlayerタグを探します。
6. プレイヤー側には3D Colliderを設定してください。PhysicsのLayer Collision Matrixで両者の衝突が許可されている必要があります。
7. かけらを複製して合計3個にし、プレイヤーが触れられる場所に配置します。

取得するとかけらが非表示になり、0/3 → 1/3 → 2/3 → 3/3と進み、MEMORY COMPLETEが表示されます。
動作だけ先に確認したい場合は、Play中に各かけらのMemoryFragmentコンポーネントのメニューから
`Collect (Play Mode)` を1回ずつ選べます。外部のクリック・インタラクションイベントからCollect()を呼ぶこともできます。

## リスタート・PCビルド

リスタートは保存済みDemo2をSingleモードで再ロードします。入力・かけら・通常のシーン内演出と位置が保存状態へ戻ります。
DontDestroyOnLoad、static変数、外部保存データはリセット対象外です。複数シーン同時ロード構成には使用しないでください。
PCビルドではFile > Build Profilesで対象PCプラットフォームを選び、Scene ListにDemo2を含めてください。
既存XRやカメラ移動の設定は変更していません。入力中にカメラが動く場合は既存移動処理側で入力欄フォーカス中の移動を抑止してください。

## 今回の確認結果

Unity 6000.4.3f1でコンパイル・Demo2への生成・シーン保存・日本語UI表示を確認済みです。
Play Modeで空入力の検索ボタンが反応し、リスタートで初期メッセージに戻ることを確認しました。
実際の場所検索通信・3個の物理取得・PC実行ファイルの動作は未確認です。取得物はまだシーンへ配置していません。

## 確認項目

- タイトル・日本語入力が表示され、検索ボタンが押せる。
- 検索ボタンのInspectorに2個のOnClick接続がある。
- 空の場所入力で「場所を入力してください」が出る。
- 有効な場所と記憶文で、従来の移動・演出が働く（通信/API設定が必要）。
- かけら3個で完了表示。同じかけらを繰り返し呼んでも重複しない。
- リスタートで0/3に戻り、完了表示が消える。
- 生成メニューを再実行してもUI・イベントが増殖しない。

## Memory Guideの追加

Demo2にMemory Guideを追加済みです。手動のInspector接続は不要です。
既存検索ボタンのApplyFromText → SearchAndMoveの2接続を維持し、検索側のイベント通知を購読します。

新規ファイルは `Assets/Scripts/MemoryGuideController.cs`、`MacTextToSpeech.cs`、`DemoFlowController.cs`、`Assets/Editor/MemoryGuideUIBuilder.cs` です。
変更した既存コードは `Assets/Scripts/PlaceSearchMover.cs` で、開始・場所確定・移動開始/完了・失敗の通知、および高さ照会の無期限待ちを解消する変更を加えています。
MemoryTextInterpreter / MemoryEffectController / MemoryMoodControllerはそのままです。

### デモの操作

1. Demo2を開きPlayします。
2. 場所に「渋谷スクランブル交差点」、記憶に「高校時代によく行った。夕方で少し寂しい思い出。」を入力します。
3. 「記憶の場所へ行く」を押します。
4. Memory Guideが表示され、Places APIで確定した場所名と入力内容に沿った案内がタイプ表示されます。
5. Mac標準のKyoko音声が読み上げ、裏で検索・高さ取得・Cesium移動が進みます。
6. Sunset + Lonelyに切り替わり、移動と案内が終わると「それでは、記憶の中へ。」と表示してフェードアウトします。
7. 検索ボタンが再び有効になり、Cesiumカメラで探索できます。

`Tools > Memory Demo > Test Guide Acceptance in Play Mode` でも上記入力を検索ボタンの既存OnClick経由で実行できます。
`Validate Memory Guide` はセリフ生成、OnClick参照維持、Raycast遮断なしをチェックします。

### 調整と待ち時間

Hierarchyの `MemoryDemoUI > MemoryGuide` を選びます。
文字速度はMemoryGuideControllerのCharacter Interval（初期値0.035秒）、読み上げのON/OFFはMacTextToSpeechのSpeech Enabledです。
案内は最低6秒表示します。移動完了から最低3秒待ち、カメラ付近の有効な街メッシュが視野内に2秒間存在することを確認します。推定読み込み率95%以上が2秒続くか、到着から12秒経過すると終了準備へ進みます。
メッシュが見つからない場合は監視を続け、12秒後に「現在の景色を表示」ボタンを出します。45秒を過ぎると再試行も可能になります。案内の表示時間が終わっても監視は止めず、遅れて街が届いた場合もフェードして表示します。
街の準備ができた後は、同じボタンで音声案内をスキップして景色へ進むこともできます。
案内全体の待ち上限は75秒で、その後の終了文・音声待ち・フェードにも上限があります。
検索失敗では成功を装わず、再試行の案内を表示して閉じます。
高さ照会がタイムアウトしても案内は閉じます。Cesium内の照会をキャンセルできない場合はリスタートで復帰してください。

Mac以外とMacのPlayerビルドではsayを実行しません。音声は外部API不要で、文章は標準入力へ渡し、シェルを使いません。
TTS失敗時も字幕は継続し、再検索・Play停止・シーン再ロードでこのコンポーネントの読み上げプロセスを止めます。
UIの全GraphicはRaycast Target OFF、CanvasGroup.blocksRaycastsはfalseです。Google attributionを覆わない右側に表示します。

### 元に戻す方法

案内だけ外す場合はPlayを止め、`Tools > Memory Demo > Remove Memory Guide` を実行してシーンを保存します。
この削除もUndo可能で、既存検索ボタンの2接続は維持されます。再追加は `Add Memory Guide` です。
案内追加時のUndoでも生成を取り消せます。
通知追加前のPlaceSearchMoverは `Docs/Backups/BeforeMemoryGuide/PlaceSearchMover.cs.txt` に保存してあります。
コードまで完全に戻す場合は、先にGuideを外し、新規4スクリプトをAssets外へ退避してからバックアップの内容をPlaceSearchMover.csに戻してください。
バックアップには直前の目線・街の調整が含まれます。通知だけ残しても購読先がなければ案内は実行されません。

### 実機確認結果

Unity 6000.4.3f1のMac Editorで、指定入力の検索、Sunset/Lonely、渋谷への到着時の表面から1.65m、終了文、パネル非表示、検索ボタンとカメラ操作フラグの復帰を確認しました。
macOS sayは案内文・終了文とも正常終了コードを確認しました。スピーカーからの実際の聞こえ方・音量は本番前に確認してください。
APIキー・Cesium Token・Tiles URL・credits設定は追加前後のハッシュ一致で変更なしを確認しています。
Windows/Questでの実機テストは行っていません。

## 扉の待機画面

Demo2にはMemoryLoadingScreenを追加済みです。最初の入力画面から、読み込み途中の街を不透明な濃紺の背景で隠します。
金色の扉、静かに動く光、行き先、準備工程の表示にMemory Guideの案内と音声を組み合わせています。
入力欄・検索・リスタートは前面に残ります。待機画面にはGraphicRaycasterを付けず、装飾はRaycast Target OFFです。

街の準備とMemory Guideの終了の両方を待ち、扉が開く動きと2.2秒のフェードで景色を公開します。
幕が開くまではカメラ入力を止め、裏側ではカメラの描画・Cesiumストリーミングを継続します。
露出や夜・夕方の設定を変更せず、暗い幕を薄くして明るく見せるため、既存の記憶演出も保たれます。
公開後はカメラ操作と検索ボタンを復帰します。

Cesiumの読み込み率は視野に応じて変動する推定値です。99.5%以上にならないまま暗幕が残る問題を修正し、近くの有効なMeshRendererの表示範囲も判定に使っています。この判定は街全体やテクスチャの最高品質での完成を保証しません。表示後も詳細や視野外の街のロードは続きます。
通信が遅いときは「現在の景色を表示」で暗幕を手動で閉じられます。この操作では途中の景色が見える場合があります。検索・高さ照会が失敗したときは移動を成功扱いせず、現在位置の景色を表示します。再検索または左下のリスタートも使用できます。
バーは準備工程を表し、全データの正確なダウンロード率ではありません。

### 設定とファイル

- 新規：Assets/Scripts/MemoryLoadingScreen.cs
- 新規：Assets/Editor/MemoryLoadingScreenBuilder.cs
- 変更：Assets/Scripts/DemoFlowController.cs
- テスト更新：Assets/Editor/MemoryGuideUIBuilder.cs
- シーン：Assets/Scenes/demo2.unity（Editor APIで生成・保存）

HierarchyのMemoryLoadingScreenでReveal Secondsを調整できます。街が見えている場合に読み込み率の安定を待つ時間はMemoryDemoUI > MemoryGuideのDemoFlowController > Maximum Arrival Wait（12秒）です。これは全検索の所要時間ではなく、到着後の待機時間です。場所検索・地面照会・音声案内の時間は別にかかります。
再生成用メニューはTools > Memory Demo > Add Cinematic Loading Screen。生成済みなら増殖せず復帰設定を更新します。
Validate Cinematic Loading Screenで不透明背景・UI表示順・Raycast非干渉・復帰ボタン接続を確認できます。
既存シーンへの更新は `Tools > Memory Demo > Apply Loading Recovery`（Demo2を開き、Play停止中）です。Editor APIでボタン生成と参照設定を行い、シーンを保存します。`Validate Loading Readiness` では7つの判定条件を確認します。
今回の変更前のコードは `Docs/Backups/BeforeLoadingRecovery` にあります。

待機画面を外す場合はPlayを止め、DemoFlowControllerのLoading Screen参照をNoneにし、HierarchyのMemoryLoadingScreenを非アクティブにしてください。
旧動作へ戻す場合はMinimum Arrival Waitを2、Maximum Arrival Waitを8に戻します。Guideの小さくしたレイアウトは残ります。
コード変更前の控えはDocs/Backups/BeforeLoadingScreenにあります。

### 今回の確認

- 起動時・検索中の画面で街が透けないことをUnity Gameビューで確認。
- 案内・音声と扉の画面が重ならず表示されることを確認。
- 渋谷の実データで読み込み率100%、案内終了、フェード終了、ボタンとカメラ復帰の受け入れテストに合格。
- 以前は30秒経過で暗幕が固定される問題がありました。今回、推定率だけでの失敗判定と監視の停止を廃止しました。
- 修正後も渋谷の実データで、案内・フェード・検索とカメラ操作の復帰に合格しました。今回のキャッシュ済み検索では到着後3.1秒で表示準備完了と判定しました（音声案内とフェード時間は別）。
- `Validate Loading Readiness` の7ケースに合格。低い推定率でも街が見えている場合の12秒後の判定、空の視野を自動公開しないこと、遅れて届く街の判定を含みます。
- `Test Loading Recovery in Play Mode` で未到着データを模擬し、手動ボタンのOnClick、案内終了後の自動復帰、検索失敗後の手動復帰に合格しました。実際の低速回線の通信速度改善を測定したものではありません。
- APIキー・Tiles URL・credits設定の値は変更なし。

## 夜の街灯（2026-10-28追加）

Demo2に演出用の暖色街灯を追加しています。記憶入力に「夜」を含めて検索すると、既存のNight判定に連動して到着地点の周囲へ最大6本を配置します。昼・夕方には街灯全体を非表示にします。

- 動作コード：`Assets/Scripts/MemoryStreetlightController.cs`
- ワンクリック設定：`Assets/Editor/MemoryStreetlightBuilder.cs`
- 街灯Prefabと素材：`Assets/MemoryDemoStreetlights/`

再設定はDemo2を開き、Play停止中に `Tools > Memory Demo > Add Night Streetlights` を実行します。Editor APIでPrefab・素材・参照を作成し、シーンを保存します。生成済みのPrefabは上書きせず再利用します。

位置は到着時の向きを基準に左右4.5m、前方6m・17m・28mを候補とし、Cesiumへ6点まとめて高さを照会します。到着面から高さが2.5mを超えて違う候補や照会に失敗した候補は使いません。道路・歩道・水面の認識は行わないため、実在の街灯位置を再現する機能ではありません。地面照会が15秒で終わらない場合は配置を見送り、街の探索は続行します。新しい場所への移動で前の街灯を消し、GlobeAnchorで原点移動に追従します。

明るさ・色・照射範囲は `WarmStreetlight.prefab > Warm Downlight` のLightで調整できます（初期値：暖色、Intensity 5、Range 14m）。リアルタイム影とColliderを付けず、既存タイルの物理メッシュ生成設定も変更していません。生成のための追加の高さ照会は夜の配置時だけ行い、毎フレームは行いません。

Unity Editorで渋谷に6本配置され、地面が暖色で照らされることを目視確認済みです。`Check Streetlights Day Night in Play Mode` で昼の非表示・夜の再点灯・重複なしを確認しました。削除する場合は `MemoryDemoUI > MemoryGuide` のMemoryStreetlightControllerを無効化または削除します。既存の検索ボタンの接続、時間帯・感情スクリプト、API接続設定は変更していません。

## 街並みを残す近景補完（2026-10-28追加）

「元の街並みを優先し、足元と小物を控えめに補う」設定として、到着地点の視線の左右に小さな舗装・ベンチ・植栽を最大4か所追加します。元の道路・横断歩道・建物メッシュの削除、クリッピング、地図全体の置換は行いません。追加したモデルは形が固定されますが、周囲に残る元データの歪みを修復する機能ではありません。

- 動作コード：`Assets/Scripts/MemoryNearFieldController.cs`
- ワンクリック設定：`Assets/Editor/MemoryNearFieldBuilder.cs`
- モデル・素材：`Assets/MemoryDemoNearField/`（BenchModuleとPlanterModule）

Demo2を開き、Play停止中に `Tools > Memory Demo > Add Conservative Near Field` を選ぶとUnity Editor APIで生成・接続・保存します。生成済みのモデルは再利用します。ベンチは木目・面取り・座面と背もたれの板、植栽は立体の葉、舗装は目地を持つメッシュです。木目は既存の `Assets/Osaka_Land/textures/wood2.jpg` を参照し、大容量の街FBX本体は読み込みません。各モジュールを1つのMeshRendererへまとめています。

各範囲は約1.2×2.4m、初期配置は視線から左右4m・前方3mと13mです。中央の見通しを残します。配置ごとに中心と四隅の計20点を一度に照会し、高低差18cm超・到着面から1m超の高さ差・無効な結果がある範囲は見送ります。舗装下には土台を設け、小さな地面のうねりとの隙間を隠します。照会は最大12秒で見送り、既存UIの待機を延長しません。

道路・歩道・水面・物体の自動分類はしないため、実在するベンチや植栽を識別して置き換えるものではありません。追加部分だけは元の表面を覆います。配置範囲内にサンプル点の間の突起などがある場合、完全な干渉回避は保証できません。特定の場所で補完が不自然な場合は、Play停止中に `MemoryDemoUI > MemoryGuide > MemoryNearFieldController` を無効化してください。Side Offsetで左右の距離を、Maximum Surface Variationで許容する高低差を調整できます。

場所を移動すると前のモデルを除去し、地理座標に固定して配置し直します。昼・夕方・夜すべてで表示し、既存の街灯に照らされます。Colliderを持たない表示用モデルなので、自由移動ではすり抜けます。`Validate Conservative Near Field` で参照・モデルサイズ・頂点数・地面条件を検査できます。

確認結果：Unity Editorの渋谷で4か所の配置、夜の街灯6本との併用、地面への接地を目視確認しました。再検索後も4か所・1グループで重複しないことを `Check Near Field in Play Mode` で確認しました。夕方の既存案内テストも成功し、暗幕解除・検索ボタン・カメラ操作が復帰しています。初回は既存の地面照会がタイムアウトしたためPlayを再起動して確認しており、通信待ち時間がなくなることを保証する変更ではありません。追加コードのコンパイルエラーは0、APIキー・Tiles URL等の保護設定は追加前後のハッシュが一致しています。

## 完全なコード

以下は配置済みファイルの全文です。

### Assets/Scripts/MemoryGameManager.cs

```csharp
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>デモUIの進行管理。既存の検索・演出処理には介入しません。</summary>
public class MemoryGameManager : MonoBehaviour
{
    public const int RequiredFragments = 3;
    public TMP_Text fragmentCountText;
    public GameObject completionDisplay;
    public TMP_Text statusText;

    private readonly HashSet<MemoryFragment> collected = new HashSet<MemoryFragment>();
    private bool restarting;
    public int CollectedCount => collected.Count;
    public bool IsComplete => CollectedCount >= RequiredFragments;

    private void Awake() => RefreshUI();

    public bool TryCollect(MemoryFragment fragment)
    {
        if (fragment == null || restarting || IsComplete || !collected.Add(fragment))
            return false;
        RefreshUI();
        return true;
    }

    private void RefreshUI()
    {
        if (fragmentCountText != null)
            fragmentCountText.text = $"記憶のかけら {CollectedCount} / {RequiredFragments}";
        if (completionDisplay != null)
            completionDisplay.SetActive(IsComplete);
    }

    // シーン全体を再ロードし、入力・取得物・移動・演出を初期状態に戻します。
    public void RestartDemo()
    {
        if (restarting) return;
        Scene scene = gameObject.scene;
        if (string.IsNullOrEmpty(scene.path))
        {
            if (statusText != null) statusText.text = "先にシーンを保存してください";
            return;
        }
#if UNITY_EDITOR
        restarting = true;
        UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
            scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
        if (!Application.CanStreamedLevelBeLoaded(scene.path))
        {
            if (statusText != null) statusText.text = "Build Profiles の Scene List にこのシーンを追加してください";
            return;
        }
        restarting = true;
        SceneManager.LoadScene(scene.path, LoadSceneMode.Single);
#endif
    }
}
```

### Assets/Scripts/MemoryFragment.cs

```csharp
using UnityEngine;

/// <summary>3Dトリガーで取得するかけら。外部イベントから Collect() も呼べます。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SphereCollider))]
public class MemoryFragment : MonoBehaviour
{
    public MemoryGameManager gameManager;
    [Tooltip("プレイヤーのルート。設定するとタグより優先されます。")]
    public Transform collectorRoot;
    public string collectorTag = "Player";
    private bool collected;

    private void Reset()
    {
        GetComponent<SphereCollider>().isTrigger = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        bool matches = collectorRoot != null
            ? other.transform == collectorRoot || other.transform.IsChildOf(collectorRoot)
            : HasCollectorTag(other.transform);
        if (matches) Collect();
    }

    private bool HasCollectorTag(Transform candidate)
    {
        // 子Colliderを持つプレイヤーも判定します。
        while (candidate != null)
        {
            if (candidate.CompareTag(collectorTag)) return true;
            candidate = candidate.parent;
        }
        return false;
    }

    [ContextMenu("Collect (Play Mode)")]
    public void Collect()
    {
        if (!Application.isPlaying || collected) return;
        if (gameManager == null)
        {
            foreach (var manager in FindObjectsByType<MemoryGameManager>(FindObjectsSortMode.None))
            {
                if (manager.gameObject.scene != gameObject.scene) continue;
                if (gameManager != null)
                {
                    Debug.LogError("MemoryGameManager が複数あります。Inspectorで指定してください。", this);
                    gameManager = null;
                    return;
                }
                gameManager = manager;
            }
        }
        if (gameManager == null || !gameManager.TryCollect(this)) return;
        collected = true;
        gameObject.SetActive(false);
    }
}
```

### Assets/Editor/DemoUIBuilder.cs

```csharp
using System;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

/// <summary>Tools > Memory Demo > Build PC Demo UI で実行します。</summary>
public static class DemoUIBuilder
{
    private const string RootName = "MemoryDemoUI";
    private const string DemoScenePath = "Assets/Scenes/demo2.unity";
    private static readonly Color Ink = new Color(0.91f, 0.94f, 0.97f);

    [MenuItem("Tools/Memory Demo/Build PC Demo UI")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (PrefabStageUtility.GetCurrentPrefabStage() != null)
        {
            Debug.LogError("Prefab Modeを閉じて、デモ用シーンを開いてください。");
            return;
        }
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(DemoScenePath) == null)
        {
            Debug.LogError("対象シーンがありません: " + DemoScenePath);
            return;
        }
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != DemoScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            scene = EditorSceneManager.OpenScene(DemoScenePath, OpenSceneMode.Single);
        }
        var existing = InScene<MemoryGameManager>(scene);
        if (existing.Length > 0 || scene.GetRootGameObjects().Any(x => x.name == RootName))
        {
            Debug.LogWarning("デモUIは生成済みです。再生成する場合は生成操作をUndoしてください。");
            if (existing.Length > 0) Selection.activeGameObject = existing[0].gameObject;
            return;
        }
        var movers = InScene<PlaceSearchMover>(scene)
            .Where(x => x.isActiveAndEnabled && x.flyToController != null).ToArray();
        var interpreters = InScene<MemoryTextInterpreter>(scene)
            .Where(x => x.isActiveAndEnabled).ToArray();
        if (movers.Length != 1 || interpreters.Length != 1)
        {
            Debug.LogError("Demo2に、Fly To Controller設定済みの有効なPlaceSearchMoverと、有効なMemoryTextInterpreterがそれぞれ1個必要です。");
            return;
        }
        var mover = movers[0];
        var interpreter = interpreters[0];
        if (!mover.isActiveAndEnabled || !interpreter.isActiveAndEnabled ||
            mover.flyToController == null || interpreter.timeController == null || interpreter.moodController == null)
        {
            Debug.LogError("検索・解析コンポーネントを有効にし、Fly To Controller / Time Controller / Mood Controller を設定してください。");
            return;
        }
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Fonts/NotoSansJP-Medium SDF.asset");
        if (font == null)
        {
            Debug.LogError("Assets/Fonts/NotoSansJP-Medium SDF.asset に日本語TMPフォントを配置してください。");
            return;
        }
        var eventSystems = UnityEngine.Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None)
            .Where(x => x.isActiveAndEnabled).ToArray();
        if (eventSystems.Length > 1)
        {
            Debug.LogError("有効なEventSystemが複数あります。1個にしてから生成してください。");
            return;
        }
        if (eventSystems.Length == 1 && !HasPCInputModule(eventSystems[0]))
        {
            Debug.LogError("既存EventSystemに、現在のInput設定に対応したPC用Input Moduleを設定してください。");
            return;
        }

        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Build Memory Demo UI");
        try
        {
            var root = new GameObject(RootName, typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(MemoryGameManager));
            SceneManager.MoveGameObjectToScene(root, scene);
            Undo.RegisterCreatedObjectUndo(root, "Create demo UI");
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            var panel = Rect("ControlPanel", root.transform, 48, 48, 600, 984);
            var background = panel.gameObject.AddComponent<Image>();
            background.color = new Color(0.035f, 0.06f, 0.10f, 0.94f);
            background.raycastTarget = false;
            Label("Title", panel, "記憶の扉", font, 42, 32, 32, 536, 72);
            Label("PlaceLabel", panel, "思い出の場所", font, 24, 32, 130, 536, 36);
            var place = Input("PlaceInput", panel, "例：京都駅", font, 32, 176, 536, 68, false);
            Label("MemoryLabel", panel, "その場所での記憶", font, 24, 32, 276, 536, 36);
            var memory = Input("MemoryInput", panel, "例：夕焼けを見た、懐かしい思い出", font, 32, 322, 536, 180, true);
            var search = Button("SearchButton", panel, "記憶の場所へ行く", font, 32, 534, 536, 76);
            var status = Label("StatusText", panel, "場所と記憶を入力してください", font, 22, 32, 636, 536, 132);
            var interpretation = Label("InterpretationText", panel, "", font, 20, 32, 784, 536, 64);
            var restart = Button("RestartButton", panel, "リスタート", font, 32, 884, 536, 64);

            var count = Label("FragmentCountText", root.transform, "記憶のかけら 0 / 3", font, 30, 0, 0, 580, 64);
            AnchorRight(count.rectTransform, 48, 48, 580, 64);
            count.alignment = TextAlignmentOptions.MidlineRight;
            var complete = Label("MemoryComplete", root.transform, "MEMORY COMPLETE", font, 40, 0, 0, 700, 90);
            AnchorRight(complete.rectTransform, 48, 128, 700, 90);
            complete.alignment = TextAlignmentOptions.MidlineRight;
            complete.color = new Color(0.95f, 0.81f, 0.48f);
            complete.gameObject.SetActive(false);

            var manager = root.GetComponent<MemoryGameManager>();
            manager.fragmentCountText = count;
            manager.completionDisplay = complete.gameObject;
            manager.statusText = status;
            Undo.RecordObjects(new UnityEngine.Object[] { mover, interpreter }, "Connect demo UI");
            place.text = mover.placeInput != null ? mover.placeInput.text : "";
            memory.text = interpreter.memoryInput != null ? interpreter.memoryInput.text : "";
            // 旧UIを残したまま非表示にします。生成操作のUndoで元に戻ります。
            HideOldUI(mover.placeInput);
            HideOldUI(mover.statusText);
            HideOldUI(interpreter.memoryInput);
            HideOldUI(interpreter.statusText);
            foreach (var oldButton in InScene<Button>(scene))
            {
                if (oldButton.transform.IsChildOf(root.transform)) continue;
                for (int i = 0; i < oldButton.onClick.GetPersistentEventCount(); i++)
                {
                    var target = oldButton.onClick.GetPersistentTarget(i);
                    if (target == mover || target == interpreter)
                    {
                        HideOldUI(oldButton);
                        break;
                    }
                }
            }
            mover.placeInput = place;
            mover.statusText = status;
            interpreter.memoryInput = memory;
            interpreter.statusText = interpretation;
            // Inspectorに保存される接続。既存の他のボタンは変更しません。
            UnityEventTools.AddPersistentListener(search.onClick, interpreter.ApplyFromText);
            UnityEventTools.AddPersistentListener(search.onClick, mover.SearchAndMove);
            UnityEventTools.AddPersistentListener(restart.onClick, manager.RestartDemo);
            PrefabUtility.RecordPrefabInstancePropertyModifications(mover);
            PrefabUtility.RecordPrefabInstancePropertyModifications(interpreter);
            EditorUtility.SetDirty(mover);
            EditorUtility.SetDirty(interpreter);
            if (eventSystems.Length == 0)
            {
                var events = new GameObject("DemoEventSystem", typeof(EventSystem));
                SceneManager.MoveGameObjectToScene(events, scene);
                Undo.RegisterCreatedObjectUndo(events, "Create EventSystem");
#if ENABLE_INPUT_SYSTEM
                Undo.AddComponent<InputSystemUIInputModule>(events);
#else
                Undo.AddComponent<StandaloneInputModule>(events);
#endif
            }
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = root;
            Undo.CollapseUndoOperations(group);
            Debug.Log("デモUIを生成しました。シーンを保存してください。取り消しはUndoで行えます。", root);
        }
        catch (Exception exception)
        {
            Undo.RevertAllDownToGroup(group);
            Debug.LogException(exception);
        }
    }

    private static T[] InScene<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<T>(true)).ToArray();

    private static void HideOldUI(Component component)
    {
        if (component == null || !component.gameObject.activeSelf) return;
        // 同じオブジェクト上の既存ロジックまで無効化しないためのガード。
        if (component.GetComponent<PlaceSearchMover>() != null ||
            component.GetComponent<MemoryTextInterpreter>() != null) return;
        Undo.RecordObject(component.gameObject, "Hide previous UI");
        component.gameObject.SetActive(false);
        PrefabUtility.RecordPrefabInstancePropertyModifications(component.gameObject);
    }

    private static bool HasPCInputModule(EventSystem events)
    {
#if ENABLE_INPUT_SYSTEM
        if (events.GetComponents<InputSystemUIInputModule>().Any(x => x.isActiveAndEnabled)) return true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (events.GetComponents<StandaloneInputModule>().Any(x => x.isActiveAndEnabled)) return true;
#endif
        return false;
    }

    private static RectTransform Rect(string name, Transform parent, float x, float y, float w, float h)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(w, h);
        return rect;
    }

    private static void AnchorRight(RectTransform rect, float right, float top, float w, float h)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
        rect.anchoredPosition = new Vector2(-right, -top);
        rect.sizeDelta = new Vector2(w, h);
    }

    private static void Stretch(RectTransform rect, float padding)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(padding, padding);
        rect.offsetMax = new Vector2(-padding, -padding);
    }

    private static TextMeshProUGUI Label(string name, Transform parent, string value,
        TMP_FontAsset font, float size, float x, float y, float w, float h)
    {
        var text = Rect(name, parent, x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.text = value;
        text.fontSize = size;
        text.color = Ink;
        text.raycastTarget = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        return text;
    }

    private static TMP_InputField Input(string name, Transform parent, string hint,
        TMP_FontAsset font, float x, float y, float w, float h, bool multiline)
    {
        var rect = Rect(name, parent, x, y, w, h);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0.13f, 0.18f, 0.24f);
        image.raycastTarget = true;
        var input = rect.gameObject.AddComponent<TMP_InputField>();
        var viewport = Rect("Text Area", rect, 0, 0, w, h);
        Stretch(viewport, 14);
        viewport.gameObject.AddComponent<RectMask2D>();
        var text = Label("Text", viewport, "", font, 25, 0, 0, w, h);
        Stretch(text.rectTransform, 0);
        text.richText = false;
        text.overflowMode = TextOverflowModes.Overflow;
        var placeholder = Label("Placeholder", viewport, hint, font, 23, 0, 0, w, h);
        Stretch(placeholder.rectTransform, 0);
        placeholder.color = new Color(0.6f, 0.66f, 0.73f);
        input.textViewport = viewport;
        input.textComponent = text;
        input.placeholder = placeholder;
        input.targetGraphic = image;
        input.lineType = multiline ? TMP_InputField.LineType.MultiLineNewline : TMP_InputField.LineType.SingleLine;
        input.characterLimit = multiline ? 1000 : 200;
        input.customCaretColor = true;
        input.caretColor = Ink;
        return input;
    }

    private static Button Button(string name, Transform parent, string caption,
        TMP_FontAsset font, float x, float y, float w, float h)
    {
        var rect = Rect(name, parent, x, y, w, h);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0.20f, 0.38f, 0.44f);
        image.raycastTarget = true;
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var label = Label("Label", rect, caption, font, 27, 0, 0, w, h);
        Stretch(label.rectTransform, 8);
        label.alignment = TextAlignmentOptions.Center;
        return button;
    }
}
```
