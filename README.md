<p align="center">
  <img src="Assets/ZenGadgets_256.png" width="96" height="96" alt="Zen Gadgets icon" />
</p>

<h1 align="center">Zen Gadgets</h1>

<p align="center">
  Windows 10 / 11 (64bit) 向けの超軽量・常駐型ネイティブユーティリティ集（全 8 ガジェット収録・AI エージェント向け CLI 対応）
</p>

---

## 特徴

- **完全ネイティブ・外部依存ゼロ**: C# / .NET 8 (WPF) + Win32 API / NVML / PDH で構築。外部通信・管理者権限・カーネルドライバ不要。
- **一体型ハブ & 個別起動の両対応**: 「Zen ハブ内でまとめて使う」か「各ガジェットを独立ウィンドウで開く」かをオプションでいつでも切替可能。
- **AI エージェント向け CLI（`--json` 対応）**: GUI を開かずヘッドレス実行でき、`status` / `launch` / `tidy` / `eject` / `clean` / `awake` / `clip` / `screen` / `gadgets` を JSON 出力＋IPC 同期で操作可能。
- **省負荷・省メモリ設計 & ON/OFF・並び順管理**: 使わないガジェットは個別に OFF にでき、一覧・トレイから隠すだけでなく常駐監視も完全停止します。サイドバー・ホーム・トレイの表示順も `↑/↓` で自由に並び替え可能。

---

## 収録ガジェット（全 8 種）

| ガジェット | 概要 |
|---|---|
| **Zen Pulse** | CPU / メモリ / GPU（NVIDIA NVML ＋ AMD・Intel PDH 対応）/ ディスク / 通信速度のリアルタイムモニター。動的トレイアイコン & ミニウィジェット（カード / スリムバー）対応 |
| **Zen Launch** | お気に入りアプリ・フォルダ・URL の 1 クリックランチャー。ドラッグ＆ドロップ登録・タイル並び替え・トレイサブメニュー直起動対応 |
| **Zen Tidy** | 自動ファイル仕分け（種別 / 日付 / カスタムルール・事前プレビュー付き）、3 段階高速 SHA-256 重複検出、大容量・古いファイル掃除、Undo 復元 |
| **Zen Eject** | USB メモリ・外付け SSD/HDD のワンクリック安全な取り外し。使用中アプリの特定＆終了（Restart Manager）、誤爆防止の非表示設定・別名設定対応 |
| **Zen Clean** | `%TEMP%`・ゴミ箱・クラッシュダンプ・キャッシュなど安全に削除できる領域だけを事前スキャン＆選択掃除 |
| **Zen Awake** | スリープ・画面消灯の一時防止（30分 / 1時間 / 2時間 / 4時間 / 無期限タイマー付き・負荷ほぼゼロ） |
| **Zen Clip** | OS イベント駆動の軽量クリップボード履歴（キーワード検索・定型文ピン留め対応） |
| **Zen Screen** | DisplayPort Hot-Plug 対策の疑似画面オフ（完全黒幕＋DDC/CI バックライト輝度 0% 自動復元＋DP 信号維持・マルチモニター個別オフ・ウィンドウ配置自動復元） |

---

## ダウンロード & 使い方（インストール不要）

1. 右側の **[Releases](../../releases/latest)** から最新の `ZenGadgets_vX.X.X_win-x64.zip`（ランタイム同梱版・事前導入不要）をダウンロードして展開します。
   - ※ すでに `.NET 8 Desktop Runtime` が導入済みの PC なら、超軽量版 `ZenGadgets-vX.X.X-lite.exe`（約 570 KB）も利用できます。
2. `ZenGadgets.exe` をダブルクリックして起動します。

> **初回起動時の Windows SmartScreen について**  
> 個人制作の未署名アプリのため、初回のみ「Windows によって PC が保護されました」と表示される場合があります。**「詳細情報」→「実行」** から起動してください（外部への通信やデータ送信は一切行いません）。

### コマンドライン操作（AI エージェント / スクリプト向け `--json` 対応）
```powershell
ZenGadgets.exe help --json                       # コマンド一覧
ZenGadgets.exe status --json                     # CPU/RAM/GPU/温度/全ドライブ残量/モニター詳細(DP・Hz・消灯状態)/ロック状態/スリープ復帰履歴/上位プロセス Top 5 を一括取得
ZenGadgets.exe launch list --json                # ランチャー一覧
ZenGadgets.exe launch add "C:\path\app.exe" --name "MyApp" --category "開発" --json
ZenGadgets.exe launch run "MyApp" --json         # 登録アプリを起動
ZenGadgets.exe launch move "MyApp" 0 --json      # リスト並び順変更
ZenGadgets.exe eject list --json                 # USB ドライブ一覧
ZenGadgets.exe eject run E: --json               # USB 安全取り外し（使用中アプリもJSON返却）
ZenGadgets.exe clean scan --json                 # 掃除可能容量スキャン
ZenGadgets.exe tidy plan "C:\Downloads" --mode category --json
ZenGadgets.exe awake on --minutes 60 --json      # スリープ防止（常駐インスタンスへIPC連携）
ZenGadgets.exe screen blackout --json            # DP安全画面オフ（--monitor DISPLAY1 指定可）
ZenGadgets.exe gadgets list --json               # ガジェットON/OFF・並び順取得
ZenGadgets.exe gadgets order pulse,launch,screen,tidy,eject,clean,awake,clip --json
```

### GUI ショートカット用引数
```text
ZenGadgets.exe --minimized      # トレイ常駐のみで静かに起動
ZenGadgets.exe --hub            # Zen ハブを開く
ZenGadgets.exe --gadget=launch  # Zen Launch を開く（pulse|launch|tidy|eject|clean|awake|clip|screen）
ZenGadgets.exe --blackout       # 全画面を即座に DP 安全オフ
```

---

## ビルド方法（開発者向け）

必要環境: `.NET 8 SDK`（Windows x64）

```powershell
# 超軽量版（.NET 8 Desktop Runtime 必要 / 約 560 KB）
dotnet publish ZenGadgets.csproj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o dist-lite

# ランタイム同梱版（事前導入不要 / 約 68 MB）
dotnet publish ZenGadgets.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o dist-standalone
```

## License

[MIT License](LICENSE)
