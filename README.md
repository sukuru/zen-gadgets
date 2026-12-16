<p align="center">
  <img src="Assets/ZenGadgets_256.png" width="96" height="96" alt="Zen Gadgets icon" />
</p>

<h1 align="center">Zen Gadgets</h1>

<p align="center">
  Windows 10 / 11 (64bit) 向けの超軽量・常駐型ネイティブユーティリティ集（全 13 ガジェット収録・見張りアラート・AI エージェント向け CLI 対応）
</p>

---

## 特徴

- **完全ネイティブ・外部依存ゼロ**: C# / .NET 8 (WPF) + Win32 / Core Audio COM / NVML / PDH で構築。管理者権限・カーネルドライバ・常時外部通信不要（GitHub 更新確認は手動ボタンを押した時のみ実行）。
- **一体型ハブ & 個別起動の両対応**: 「Zen ハブ内でまとめて使う」か「各ガジェットを独立ウィンドウで開く」かをオプションでいつでも切替可能。
- **見張りアラート通知（追加負荷ゼロ）**: Zen Pulse の既存計測に相乗りし、GPU / CPU 温度やドライブ空き容量がしきい値を超えた時だけデスクトップ通知でお知らせ（30分クールダウン付き）。
- **AI エージェント向け CLI（`--json` 対応）**: GUI を開かずヘッドレス実行でき、全ガジェットの参照・操作を JSON 出力＋IPC 同期で自動化可能。
- **省負荷・省メモリ設計 & ON/OFF・並び順管理**: 使わないガジェットは個別に OFF にでき、一覧・トレイから隠すだけでなく常駐監視も完全停止します。サイドバー・ホーム・トレイの表示順も `↑/↓` で自由に並び替え可能。

---

## 収録ガジェット（全 13 種）

| ガジェット | 概要 |
|---|---|
| **Zen Pulse** | CPU / メモリ / GPU（NVIDIA NVML ＋ AMD・Intel PDH 対応）/ 温度 / 全ドライブ容量 / 上位プロセス Top 5 のリアルタイムモニター。動的トレイアイコン・ミニウィジェット・見張りアラート通知対応 |
| **Zen Launch** | お気に入りアプリ・フォルダ・URL の 1 クリックランチャー。`.ico`/`.lnk`/`.url` アイコン取得、D&D 登録、タイル並び替え、トレイ直起動対応 |
| **Zen Tidy** | 自動ファイル仕分け（種別 / 日付 / カスタムルール・事前プレビュー付き）、3 段階高速 SHA-256 重複検出、大容量・古いファイル掃除、Undo 復元 |
| **Zen Eject** | USB メモリ・外付け SSD/HDD のワンクリック安全な取り外し。使用中アプリの特定＆終了（Restart Manager）、非表示設定・別名設定対応 |
| **Zen Clean** | `%TEMP%`・ゴミ箱・クラッシュダンプ・キャッシュなど安全に削除できる領域だけを事前スキャン＆選択掃除 |
| **Zen Awake** | スリープ・画面消灯の一時防止（30分 / 1時間 / 2時間 / 4時間 / 無期限タイマー付き・待機負荷ゼロ） |
| **Zen Clip** | OS イベント駆動の軽量クリップボード履歴（キーワード検索・定型文ピン留め対応） |
| **Zen Screen** | DisplayPort Hot-Plug 対策の疑似画面オフ（完全黒幕＋DDC/CI バックライト輝度 0% 自動復元＋DP 信号維持・マルチモニター個別オフ・ウィンドウ配置自動復元） |
| **Zen Pin** | 開いている任意のウィンドウをワンクリックで「常に最前面」固定＆透過度（35%〜100%）調整、一括解除対応 |
| **Zen Audio** | Core Audio (`IPolicyConfig`) による再生出力デバイス（スピーカー⇔ヘッドホン）の 1 クリック切替、マスター音量・ミュート操作、トレイサブメニュー直切替 |
| **Zen Note** | 複数メモを 0.5 秒自動保存する超軽量クイックメモ帳。検索・ピン留め・文字数/行数カウント・`.txt`/`.md` 書き出し対応 |
| **Zen Snap** | ドラッグ＆ドロップで画像を一括リサイズ・圧縮（JPG/PNG/BMP）し、SNS 投稿前の EXIF / GPS 位置情報を完全削除（EXIF 回転補正対応） |
| **Zen Rename** | 置換・正規表現・先頭/末尾文字・連番・更新日付付与・拡張子変更のリアルタイムプレビュー付き一括リネーム＆安全な 2 段階 Undo 復元 |

---

## ダウンロード & 使い方（インストール不要）

1. 右側の **[Releases](../../releases/latest)** から最新の `ZenGadgets_v2.0.0_win-x64.zip`（ランタイム同梱版・事前導入不要）をダウンロードして展開します。
   - ※ すでに `.NET 8 Desktop Runtime` が導入済みの PC なら、超軽量版 `ZenGadgets-v2.0.0-lite.exe`（約 650 KB）も利用できます。
2. `ZenGadgets.exe` をダブルクリックして起動します。

> **初回起動時の Windows SmartScreen について**  
> 個人制作の未署名アプリのため、初回のみ「Windows によって PC が保護されました」と表示される場合があります。**「詳細情報」→「実行」** から起動してください。

### コマンドライン操作（AI エージェント / スクリプト向け `--json` 対応）
```powershell
ZenGadgets.exe help --json                       # 全コマンド一覧
ZenGadgets.exe status --json                     # CPU/RAM/GPU/温度/全ドライブ残量/モニター詳細/ロック状態/スリープ復帰履歴/上位プロセス Top 5
ZenGadgets.exe audio list --json                 # オーディオ出力デバイス・音量一覧
ZenGadgets.exe audio set "ヘッドホン" --json       # 出力デバイスを切替（volume / mute も対応）
ZenGadgets.exe pin list --json                   # ウィンドウ一覧・最前面/透過状態
ZenGadgets.exe note list --json                  # メモ一覧（get / add / delete 対応）
ZenGadgets.exe snap convert "photo.png" --format jpg --max-edge 1920 --json
ZenGadgets.exe rename preview "C:\Work" --prefix "2026_" --number --json
ZenGadgets.exe launch list --json                # ランチャー一覧（add / run / remove / move 対応）
ZenGadgets.exe eject list --json                 # USB ドライブ一覧（run 対応）
ZenGadgets.exe clean scan --json                 # 掃除可能容量スキャン（run 対応）
ZenGadgets.exe tidy plan "C:\Downloads" --mode category --json
ZenGadgets.exe awake on --minutes 60 --json      # スリープ防止（常駐インスタンスへIPC連携）
ZenGadgets.exe screen blackout --json            # DP安全画面オフ（--monitor DISPLAY1 指定可）
ZenGadgets.exe update check --json               # GitHub Releases の最新版を手動確認
ZenGadgets.exe gadgets list --json               # 全 13 ガジェットの ON/OFF・並び順取得
```

### GUI ショートカット用引数
```text
ZenGadgets.exe --minimized      # トレイ常駐のみで静かに起動
ZenGadgets.exe --hub            # Zen ハブを開く
ZenGadgets.exe --gadget=audio   # 指定ガジェットを開く（pulse|launch|tidy|eject|clean|awake|clip|screen|pin|audio|note|snap|rename）
ZenGadgets.exe --blackout       # 全画面を即座に DP 安全オフ
```

---

## ビルド方法（開発者向け）

必要環境: `.NET 8 SDK`（Windows x64）

```powershell
# 超軽量版（.NET 8 Desktop Runtime 必要 / 約 650 KB）
dotnet publish ZenGadgets.csproj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o dist-lite

# ランタイム同梱版（事前導入不要 / 約 68 MB）
dotnet publish ZenGadgets.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o dist-standalone
```

## License

[MIT License](LICENSE)
