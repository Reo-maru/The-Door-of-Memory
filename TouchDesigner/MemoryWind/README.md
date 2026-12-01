# 記憶の扉：TouchDesigner → ANTARI AF-3 連動

> 2026-10-31追記：ユーザー指定の `student.toe` にTouchDesigner単体版を実装しました。
> Unityを使わない操作は [STUDENT_README.md](STUDENT_README.md) を参照してください。
> 下記は将来OSC連動へ戻す場合の説明です。ネットワーク生成時のInput Sourceは現在Memory Textで、OSC受信はOFFです。

対象シーンは `Assets/Scenes/demo2.unity`。UnityとTouchDesignerを同じPCで動かします。
UnityからOSC/UDPを送り、TouchDesignerでAF-3用のDMXに変換します。入力した場所名・記憶の本文は送信せず、風量と進行状態のみを送ります。

```text
Unity Demo2
  記憶のキーワード判定 → 街が表示されたら風量要求
        ↓ OSC / 127.0.0.1:9000 / 10回毎秒
TouchDesigner
  受信 → 通信監視 → 風量上限・立ち上がり → 512ch DMXフレーム
        ↓ DMX Out CHOP（USB-DMX または Art-Netノード）
ANTARI AF-3 / 1chモード
```

## 実装範囲と未確認の項目

- Unityの送信、記憶の判定、Demo2への接続を実装。
- TouchDesignerのノードを自動生成するPythonスクリプトを用意。
- TouchDesigner 2025.33230が後から利用可能になり、`student.toe` 内でノード生成とエラーのないcookを確認しました。実DMX出力は未検証です。
- AF-3の仕様は公式マニュアルで確認済み。DMXインターフェースの機種、実機のアドレス設定、実際の風量は未確認です。
- 初期状態では実機出力OFF。実機設定後に受信を確認してから有効化します。

## 1. Unity側

1. Demo2を開く。今回の接続はシーンに保存済みです。
2. 再構築する場合は、Playを止めて `Tools > Memory Demo > Wind > Add TouchDesigner OSC Link`。
3. `MemoryDemoUI / MemoryGuide` の `MemoryWindOscSender` を確認。
4. `Destination Ip = 127.0.0.1`、`Destination Port = 9000`、`Interpret Memory = ON`。
5. Play後に場所と記憶を入力し、既存の「記憶の場所へ行く」を押します。

検索ボタンの既存2接続（ApplyFromText、SearchAndMove）は変更していません。検索開始で文章の判定結果を固定し、到着後、待機画面が完全に開いてから風の要求を送ります。読み込み中・検索失敗・3個取得完了・再検索・リスタート・Play終了では停止を要求します。

Inspector下部に判定理由と風量要求、ソフトウェア停止ボタンを表示します。`Stop When Unfocused` は初期ONなので、TouchDesignerへ画面を切り替えると風量要求は0になります。通常の実演中はUnityのGameビューを前面にしてください。バックグラウンドでも動かす必要がある場合だけ、この設定とUnityのバックグラウンド実行設定を調整します。

`Maximum Strength = 0.3` が初期上限です。0.3は要求値の上限であり、実際の風速・回転数の30%を保証する値ではありません。送信先IP・ポート変更はPlay停止中に行ってください。

## 2. 記憶から風量への対応

| 優先順 | 記憶の表現例 | 要求値 | AF-3のDMX値（立ち上がり後） |
|---|---|---:|---:|
| 1 | 無風、風がない、室内、部屋、教室、図書館 | 0 | 0 |
| 2 | 強風、台風、嵐、強い風 | 0.30 | 81 |
| 3 | そよ風、微風、優しい風 | 0.10 | 31 |
| 4 | 海辺、海岸、砂浜、潮風、海で | 0.25 | 68 |
| 5 | 山頂、高原、草原、屋上 | 0.22 | 61 |
| 6 | 公園、木陰、森林、散歩 | 0.12 | 36 |
| 7 | 上記がなく、既存の感情判定がLonely | 0.08 | 26 |
| 7 | 上記がなく、既存の感情判定がBright | 0.18 | 51 |
| 7 | 上記がなく、既存の感情判定がNostalgic | 0.12 | 36 |

空欄は標準値0.15。単純な日本語キーワード判定なので、複雑な否定・比喩・文章全体の意味は理解しません。たとえば「海辺の部屋」は室内として無風になります。調整箇所は `Assets/Scripts/MemoryWindRules.cs`。場所入力ではなく「記憶入力」の文章を使います。

## 3. TouchDesigner側を自動生成

このフォルダーの `.py` ファイルを同じ場所に置きます。TouchDesignerで新規プロジェクトを開き、`/project1` が存在する状態でTextportに次の2行を実行してください。

```python
ROOT = '/Users/reo/Documents/Create/Graduationwork/TouchDesigner/MemoryWind'
exec(compile(open(ROOT + '/build_memory_wind.py', encoding='utf-8').read(), ROOT + '/build_memory_wind.py', 'exec'))
```

`/project1/memory_wind` に以下のノードを生成します。

- `unity_osc`：OSC In DAT。ポート9000、送信元127.0.0.1のみ受理。
- `wind_core`：受信内容検査、通信断検出、上限とDMX変換。
- `runtime` / `osc_callbacks` / `dmx_callbacks`：TouchDesignerとの接続。
- `watchdog`：毎フレーム監視。受信値が変わらなくても停止監視を継続。
- `dmx_frame`：Script CHOP。512チャンネル×1サンプル、値は0〜255。
- `dmx_out`：DMX Out CHOP。30Hz、初期の送信先はloopback、出力OFF。
- `status`：受信の鮮度、風量、DMX値、出力有効状態の表示。

生成後にTouchDesignerのSave Asで `.toe` を保存します。Pythonの内容はDATへ埋め込むので、作成後は元Pythonファイルの場所に依存しません。ソースを編集した後はDATへの反映または再生成が必要です。既存の `memory_wind` があれば上書きせず停止します。

外部OSCを使う場合のみ、ExperienceページのInput SourceをOSCへ切り替えます。Memory Textの間はOSCポートを開きません。

`.toe` を開き直すとArmとHardware EnabledをOFFへ戻します。初回はUnityが入力待ちの状態から接続してください。すでに街が表示された後に受信を開始した場合、新セッションの停止パケットを待つため、Unityをリスタートしてから入力します。

## 4. AF-3とDMXインターフェースの設定

[ANTARI AF-3公式マニュアル §9](https://antari.com/wp-content/uploads/AF-3.pdf)では、1チャンネルモードで0〜5が停止、6〜254が速度調整、255が最大です。本実装は停止0、運転範囲6〜255を使用します。モード切替DIPがある個体はSW11をOFF（1ch）にします。本体のラベル・該当する版の説明書も確認してください。

1. AF-3を1chモードにし、DMX開始アドレスを決めます。初期設定は1。アドレス1ならアドレス用DIP1がON、2〜9がOFFです。
2. AF-3のDMX INをDMXインターフェースの出力に接続します。AF-3の電源接続とは別です。
3. `memory_wind` のカスタムパラメーターで `Dmxaddress` を本体と合わせます。`Stopvalue=0` / `Runmin=6` / `Runmax=255`。
4. `dmx_out` のInterfaceを接続機器に合わせます。
   - USB-DMX：対応する機種を選びDevice / Serial Portを設定。
   - Art-Net：InterfaceをArt-Netにし、Network AddressをDMXノードのIPへ変更。Net / Subnet / Universeもノードと合わせる。
5. `Format = Packet Per Sample`、`Rate = 30` を維持。
6. AF-3のモード・アドレスを確認したら `Profileverified` をON。

**DMX機器の機種名が未確認なので、Interface・デバイス選択はまだ確定していません。** AF-3をPCのUSBポートへ直接接続する構成ではなく、対応DMXインターフェースが必要です。

この実装はAF-3専用の1ユニバースを出します。指定チャンネル以外はすべて0です。ほかの照明・機器がいるユニバースにはそのまま接続せず、既存DMX制御との統合を先に行ってください。

## 5. 操作と停止

1. まず `Hardwareenabled=OFF` のままUnityをPlayし、`status` の `osc_fresh=1` を確認。
2. `Arm=ON` にして、街の表示後に `fan_dmx_byte` が変化することを確認。これはまだ値のプレビューで、実機には出力しません。
3. `Arm=OFF` に戻し、DMX値が0になることを確認。
4. 機器の配線と送信先を設定後、`Hardwareenabled=ON` にして停止値0を送り、最後に `Arm=ON`。
5. 終了時は先に `Arm=OFF` にして実機の停止を確認し、その後にHardware EnabledをOFFにします。

停止は `Emergency=ON` または `Arm=OFF`。通信が1秒以上途切れた場合も停止値に戻します。通信断・Emergencyから復帰した後は `Arm=OFF → ON` の操作が必要です。Unityのシーン再起動時も一度Armを戻してください。風の立ち上がりはなだらかに、停止要求は次の処理フレームで直ちにDMX停止値へ変換します。ファンの羽根が止まるまでには実機の減速時間があります。

ArmをOFFにしてもDMX Out自体は有効のままにし、停止値を送り続けます。DMX OutのActiveを先に切ると、機器側が最後の値を保持する可能性があります。

TouchDesignerやPCそのものが停止・フリーズすると、このソフトウェア監視も動きません。DMX信号消失時のAF-3／インターフェースの動作は実機で確認し、実機を止められる操作を用意してください。AF-3の公式説明書には人へ直接向けない旨があるため、体験者へ直接吹き付ける配置を避け、設置は同説明書に従ってください。

## 6. 実機を使わない確認

TouchDesignerを停止してポート9000を空け、ターミナルで次を実行します。

```sh
cd /Users/reo/Documents/Create/Graduationwork
python3 TouchDesigner/MemoryWind/osc_probe.py --seconds 120
```

UnityをPlayし、検索から街の表示へ進み、Playを終了します。期待する流れはphase=0 / 1ではactive=0、phase=2でactive=1と記憶に対応した値、終了時phase=5と値0です。無風の記憶ならphase=2でもactive=0です。結果は `/tmp/memory-wind-probe.jsonl`。このツールは受信専用で、DMXを送りません。

```sh
python3 -m unittest discover -s TouchDesigner/MemoryWind -p 'test_wind_core.py' -v
```

Unityのメニュー `Tools > Memory Demo > Wind > Test Memory Wind Rules` で日本語判定も確認できます。

## 通信仕様とファイル

OSCアドレスは `/memory/wind/v1`、型タグは `,siiif`。

| 引数 | 型 | 内容 |
|---|---|---|
| session | string | Unityの実行セッションID |
| sequence | int32 | パケットの連番。同値・逆順を拒否 |
| phase | int32 | 0待機 / 1読込 / 2探索 / 3失敗 / 4完了 / 5停止 |
| active | int32 | 0停止 / 1風量要求有効 |
| strength | float32 | 0〜1。初期上限0.3 |

UDPは到達保証がなく、送信成功は受信成功を意味しません。重複・古い連番では監視タイマーを更新しません。OSC認証機能はありません。同一PCのloopbackを初期構成とし、外部ネットワークには公開しません。

- `Assets/Scripts/MemoryWindOscSender.cs`：イベント接続・OSC送信。
- `Assets/Scripts/MemoryWindRules.cs`：記憶からの風量判定。
- `Assets/Editor/MemoryWindBuilder.cs`：Unity Editor APIでDemo2に追加・保存・検証。
- `TouchDesigner/MemoryWind/build_memory_wind.py`：TDネットワーク生成。
- `TouchDesigner/MemoryWind/wind_core.py`：独立してテストできる受信・DMX変換。
- `TouchDesigner/MemoryWind/td_runtime.py`：TDコールバック。
- `TouchDesigner/MemoryWind/test_wind_core.py` / `osc_probe.py`：検証。

シーンの変更前バックアップは `Assets/Scenes/MemoryDemoBackups/demo2_BeforeWind.unity`。Scene / PrefabのYAMLは直接編集していません。

参照：[Derivative OSC In DAT](https://derivative.ca/UserGuide/OSC_In_DAT)、[DMX Out CHOP](https://derivative.ca/UserGuide/DMX_Out_CHOP)、[Execute DAT](https://derivative.ca/UserGuide/Execute_DAT)、[ANTARI公式](https://antari.com/wp-content/uploads/AF-3.pdf)。
