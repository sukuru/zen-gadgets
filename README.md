<p align="center">
  <img src="Assets/ZenGadgets_256.png" width="96" height="96" alt="Zen Gadgets icon" />
</p>

<h1 align="center">Zen Gadgets</h1>

<p align="center">
  Windows 10 / 11 (64bit) 向けの超軽量・常駐型ネイティブユーティリティ集（全 18 ガジェット + コマンドパレット + ホットキー + AI エージェント向け CLI）
</p>

---

## 特徴

- **完全ネイティブ・外部 NuGet 依存ゼロ**: C# / .NET 8 (WPF) + Win32 / Core Audio COM / NVML / PDH / Windows 標準 OCR で構築。管理者権限・カーネルドライバ・常時外部通信不要。
- **Zen Palette（コマンド検索 `Alt+Space`）& グローバルホットキー**: どの作業中でもキーボード 1 発でアプリ起動・出力切替・画面オフ・範囲 OCR・スポイト・メモ検索を実行（待機 CPU 0%）。
- **一体型ハブ & 個別ウィンドウ両対応 + サイドバー概要切替**: 項目名の下の短い日本語説明も 1 クリックで ON/OFF 可能。
- **見張りアラート通知 & 設定丸ごとバックアップ**: GPU/CPU 温度・ドライブ残量のしきい値通知（30 分クールダウン）や、全設定を 1 ファイルでエクスポート/インポート可能。
- **AI エージェント向け CLI（`--json` 対応）**: GUI を開かずヘッドレス実行でき、全ガジェットの参照・操作を JSON 出力＋IPC 同期で自動化可能。

---

## 収録ガジェット（全 18 種）

| ガジェット | 概要 |
|---|---|
| **Zen Pulse** | CPU / メモリ / GPU（NVIDIA NVML ＋ AMD・Intel PDH）/ 温度 / 全ドライブ容量 / 上位プロセス Top 5 のリアルタイムモニター＋見張りアラート通知 |
| **Zen Launch** | お気に入りアプリ・フォルダ・URL の 1 クリックランチャー（`.ico`/`.lnk`/`.url` アイコン取得・D&D 登録・並び替え・トレイ直起動） |
| **Zen Tidy** | 自動ファイル仕分け（種別 / 日付 / カスタムルール）、3 段階高速 SHA-256 重複検出、大容量掃除、Undo 復元 |
| **Zen Eject** | USB メモリ・外付け SSD/HDD の安全な取り外し・使用中アプリ特定＆終了（Restart Manager） |
| **Zen Clean** | `%TEMP%`・ゴミ箱・クラッシュダンプ・キャッシュなど安全な領域だけの事前スキャン＆掃除 |
| **Zen Awake** | スリープ・画面消灯の一時防止（30分 / 1時間 / 2時間 / 4時間 / 無期限・待機負荷ゼロ） |
| **Zen Clip** | OS イベント駆動の軽量クリップボード履歴（検索・定型文ピン留め） |
| **Zen Screen** | DisplayPort Hot-Plug 対策の疑似画面オフ（黒幕＋DDC/CI 輝度 0% 自動復元＋配置自動復元） |
| **Zen Pin** | 任意のウィンドウをワンクリックで「常に最前面」固定＆透過度（35%〜100%）調整 |
| **Zen Audio** | スピーカー⇔ヘッドホン 1 クリック切替、**デバイス別の個別音量調整**、および**稼働中アプリ別の個別音量ミキサー＆個別ミュート**（Core Audio セッション制御） |
| **Zen Note** | 複数メモを 0.5 秒ごとに自動保存。検索・ピン留め・`.txt`/`.md` 書き出し |
| **Zen Snap** | 画像の一括リサイズ・圧縮（JPG/PNG/BMP）＆ EXIF/GPS 位置情報の完全削除 |
| **Zen Rename** | 置換・正規表現・連番・日付付与・拡張子変更のリアルタイムプレビュー付き一括リネーム＆安全 Undo |
| **Zen Color** | 拡大ルーペ付き画面スポイト＆ `HEX / RGB / HSL / WPF` カラーコード変換・履歴保存 |
| **Zen OCR** | 画面の範囲ドラッグ選択＆画像からの完全オフライン日本語/英語テキスト文字起こし（Windows 標準 OCR） |
| **Zen Timer** | ポモドーロ（25分/5分）・プリセットカウントダウン・ストップウォッチ（通知＆音対応） |
| **Zen Net** | 使用中 TCP/UDP ポート＆プロセス特定・終了、ローカル/外部 IP 確認、**Wake-on-LAN** 遠隔起動 |
| **Zen QR** | URL・テキスト・Wi-Fi 接続情報の完全オフライン QR コード生成（PNG 保存＆画像コピー） |

---

## デフォルトのグローバルショートカットキー（設定で変更・OFF 可能）

| ショートカット | 動作 |
|---|---|
| `Alt + Space` | **Zen Palette**（コマンド・アプリ・出力切替・メモ一発検索） |
| `Ctrl + Alt + S` | **Zen Screen** 全画面オフ / 復帰トグル |
| `Ctrl + Alt + A` | **Zen Audio** 出力デバイスを次へ切替（スピーカー⇔ヘッドホン） |
| `Ctrl + Alt + V` | **Zen Clip** クリップボード履歴を開く |
| `Ctrl + Alt + O` | **Zen OCR** 範囲選択して文字起こし＆自動コピー |
| `Ctrl + Alt + C` | **Zen Color** 画面スポイトを起動＆HEX 自動コピー |

---

## ダウンロード & 使い方（インストール不要）

1. 右側の **[Releases](../../releases/latest)** から最新の `ZenGadgets_v3.1.0_win-x64.zip`（ランタイム同梱版・事前導入不要）をダウンロードして展開します。
   - ※ `.NET 8 Desktop Runtime` 導入済み PC なら超軽量版 `ZenGadgets-v3.1.0-lite.exe`（約 1 MB）も利用できます。
2. `ZenGadgets.exe` をダブルクリックして起動します。

### AI エージェント / スクリプト向け CLI（`--json` 対応）
```powershell
ZenGadgets.exe help --json                       # 全コマンド一覧
ZenGadgets.exe status --json                     # CPU/RAM/GPU/温度/ドライブ/モニター/ロック/スリープ履歴/上位プロセス
ZenGadgets.exe color convert "#38BDF8" --json    # HEX/RGB/HSL 変換
ZenGadgets.exe ocr file "screenshot.png" --json  # オフライン OCR 文字起こし
ZenGadgets.exe timer start 3 --label "麺" --json # カウントダウン開始（pomodoro / stop / status 対応）
ZenGadgets.exe net ports --json                  # 使用中ポート＆プロセス一覧（adapters / ip / wol 対応）
ZenGadgets.exe qr generate "https://example.com" --out qr.png --json
ZenGadgets.exe backup export "backup.json" --json # 全設定エクスポート / import
ZenGadgets.exe audio list --json                 # 出力デバイス別音量＆アプリ別音量セッション一覧
ZenGadgets.exe audio app-volume "chrome" 50 --json # アプリ別の個別音量を変更（app-mute / device-volume も対応）
ZenGadgets.exe gadgets list --json               # 全 18 ガジェット ON/OFF・並び順管理
```

## License

[MIT License](LICENSE)
