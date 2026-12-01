# student.toe：AF-3用の記憶と風のコントローラー

Unityを起動せず、TouchDesignerだけで操作する版です。外部OSC受信は初期OFFです。
ファイル：`/Users/reo/Desktop/student.toe`
元ファイルのバックアップ：`/Users/reo/Desktop/student_before_af3_20261031.toe`

## 操作

1. `student.toe` をTouchDesignerで開きます。
2. `/project1/AF3_CONTROL_PANEL` のノードを右クリックし、Viewを開きます。
3. 「入力例」で海辺・そよ風・強い風・室内を選ぶか、「記憶の文章」を入力します。
4. 「開始 / 記憶を反映」を押します。
5. 「記憶の判定」「風量要求」「AF-3 DMX値」を確認します。
6. 「停止」を押すとDMX値0に戻ります。

文章を変更したら再び「開始 / 記憶を反映」を押してください。文章はキーワードで判定し、外部の生成AIサービスには送りません。

| 記憶の例 | 要求値 | DMX値（初期設定、立ち上がり後） |
|---|---:|---:|
| 海辺で友達と過ごした | 0.25 | 68 |
| そよ風が吹いていた | 0.10 | 31 |
| 強い風が吹いていた | 0.30 | 81 |
| 部屋で過ごした／無風 | 0 | 0 |

風量要求の上限は初期0.3です。実際の風速・回転数の30%を意味するものではありません。
停止は次の処理フレームでDMX停止値に戻します。羽根の停止までは実機の減速時間があります。
「ソフトウェア緊急停止」をONにした場合はOFFへ戻してから「開始」を押してください。

## 実機への接続

**初期状態は実機出力OFFです。画面上のDMX値だけが変わります。**
PCとAF-3の間には、TouchDesignerが対応するUSB-DMXインターフェース、またはArt-Net→DMXノードが必要です。接続機器の機種名はまだ未確認です。

1. AF-3を1chモードに設定し、本体のDMXアドレスを決めます。初期設定は1。
2. `/project1/memory_wind` の `AF3 Hardware` ページで、`Dmxaddress` を本体と合わせます。
3. `/project1/memory_wind/dmx_out` のInterfaceを接続機器に合わせます。USB-DMXは機種とDevice / Serial Port、Art-NetはノードのIPとNet / Subnet / Universeを設定します。
4. 停止0、最小運転値6、最大255、Packet Per Sample、Rate 30を使用します。
5. 本体の1chモード・アドレスを確認して `Profileverified` をON。
6. 「停止」状態で `Hardwareenabled` をONにし、停止値0を送ります。その後、操作パネルの「開始」を押します。
7. 終了時は「停止」を押して実機停止を確認してから、`Hardwareenabled` をOFFにします。

Arm OFFでもDMX Outを有効にしておくことで、停止値を送り続けます。DMX Outを先にOFFにすると、機器が最後の値を保持する可能性があります。
TouchDesigner／PC自体がフリーズ・終了したときはソフトウェアの停止処理は保証できません。実機・DMXインターフェースの信号消失時の動作を確認してください。
このネットワークは指定チャンネル以外を0にするので、AF-3専用のユニバースで使ってください。

AF-3のDMX仕様と1chモードは[ANTARI公式マニュアル §9](https://antari.com/wp-content/uploads/AF-3.pdf)に準拠しています。同説明書では人へ直接向けないよう指示されているため、設置も説明書に従ってください。

## 起動時と構成

開き直すと風の開始状態と実機出力をOFFに戻します。再起動だけでファンを動かしません。
Pythonコードはtoe内のDATに埋め込まれ、元のPythonファイルの場所に依存しません。

- `memory_wind`：文章判定、風量上限、停止監視、DMX変換。
- `AF3_CONTROL_PANEL`：入力例、文章入力、開始・停止、状態表示。
- `memory_wind/status`：診断テーブル。
- `memory_wind/dmx_frame`：512chのDMX値。
- `memory_wind/dmx_out`：実機への送信。初期OFF。
- `memory_wind/unity_osc`：将来の外部連動用。現在OFFで、Unityを使用しません。

TouchDesignerの自動連番保存で `student.1.toe` などができる場合があります。作業完了版の保存先は `student.toe` に統一します。

## 確認済みの内容

TouchDesigner 2025.33230内で海辺68・そよ風31・強い風81・室内0の4ケースと、各ケースの停止後0を確認しました。ノードエラーは0、OSC受信と実機送信はOFFです。AF-3実機の回転確認はまだ行っていません。

`test_student_in_td.py` はTouchDesignerのTextport専用です。通常のPythonでは `python3 -m unittest discover -s TouchDesigner/MemoryWind -p 'test_wind_core.py' -v` を使用してください。
