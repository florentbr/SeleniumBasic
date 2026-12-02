# 開発指示書 — SeleniumBasic 互換・ドライバ不要版

このリポジトリは florentbr/SeleniumBasic（BSD-3-Clause、最終リリース v2.0.9.0 / 2016）のフォーク。
作業を始める前に必ずこのファイルを読むこと。

## 目的（一文で）

**既存の SeleniumBasic マクロを1行も直さずに、chromedriver なしで Chrome / Edge を動かす。**

- ドライバのバージョンずれ（"session not created" など）をなくす
- .NET Framework 3.5 依存をなくす（Windows 11 の新しい版では標準機能でなくなり、サポートは 2029-01-09 まで）
- 2026-10 の Windows 更新 KB5127936 で `Driver.Start` が止まった問題を直す（`Selenium/Internal/EndPointExt.cs` の `GetTcpTable` によるポート確認が原因）

## やらないこと

- IE / PhantomJS / Opera ドライバの保守（ブラウザ自体が終了。コードは残してよいが手を入れない）
- 新しい独自 API の追加。互換が最優先で、便利機能は後回し
- Excel や Office 本体への依存（テストは Excel なしで回す）

## 互換の定義（壊してはいけないもの）

既存マクロは「参照設定」で型ライブラリを指し、`New Selenium.ChromeDriver` のように ProgID で生成する。次を変えると既存マクロが壊れる。

- アセンブリ / 型ライブラリの GUID `0277FC34-FD1B-4616-BB19-A9AABCAF2A70`（`Selenium/Properties/AssemblyInfo.cs`）
- すべての ProgID（`Selenium.WebDriver`, `Selenium.ChromeDriver`, `Selenium.EdgeDriver`, `Selenium.By`, `Selenium.Keys`, …）と CLSID / IID
- `Selenium/ComInterfaces/_*.cs` のメンバー名・引数・既定値・DispId・順序
- エラー番号とメッセージの形（`Selenium/Errors/`）。マクロが `Err.Number` で分岐していることがある
- 暗黙の待機（要素が見つかるまで待つ）の挙動と既定のタイムアウト

`ComInterfaces` を変更する PR は、何を変えたか・既存マクロに影響がないかを必ず説明すること。原則は「触らない」。

## 設計方針：ドライバを「プロセス内の翻訳器」に置き換える

ライブラリの全メンバーは最終的に `Selenium/Core/RemoteServer.cs` の
`Send(RequestMethod, relativeUri, params)` を通って、chromedriver に JSON Wire Protocol の HTTP 要求を送っている。
使われている経路は約 62 種類（`/url`, `/element`, `/click`, `/value`, `/text`, `/execute`, `/frame`, `/window_handles`, `/screenshot`, `/alert_text` など）。

そこで、

1. `RemoteServer` の公開面（`Send` 系）をインターフェース化する（例 `IRemoteServer`）
2. 既存の HTTP 実装はそのまま残す（Firefox や、ドライバ方式を選んだとき用）
3. 新しく `CdpServer` を作り、同じ `Send(method, uri, params)` を受けて **Chrome DevTools Protocol の呼び出しに翻訳し、JSON Wire 形式の応答を返す**
4. `ChromeDriver` / `EdgeDriver` は既定で `CdpServer` を使う。設定で従来のドライバ方式に戻せるようにする

こうすれば `WebDriver.cs`（約 1000 行）や `WebElement.cs`（約 750 行）など上の層は一切変えずに済み、互換が保たれる。
**上の層を書き換えて CDP を直接呼ぶ実装はしないこと。**

### CdpServer の実装メモ

- **起動**：ブラウザの実行ファイルをレジストリ（`App Paths`）と既定の場所から探し、`--remote-debugging-pipe`（第一候補）または `--remote-debugging-port=0` で起動。`--user-data-dir` は一時フォルダ（または `SetProfile` で指定されたフォルダ）。`AddArgument` / `SetPreference` / `SetBinary` を反映する
- **ポート確認に `GetTcpTable` を使わない**（KB5127936 の教訓）。pipe なら不要、port なら `DevToolsActivePort` ファイルを読む
- **要素**：CDP の `Runtime.RemoteObject.objectId` を要素 ID として保持し、JSON Wire の `ELEMENT` 値に対応づける。ページ遷移で無効になったら StaleElement 相当のエラー
- **検索**：id / name / class / css / tag / link text は `querySelectorAll` 等、XPath は `document.evaluate` を `Runtime.callFunctionOn` で実行。暗黙の待機は既存の Timeouts 値でポーリング
- **クリック**：`scrollIntoViewIfNeeded` → `DOM.getContentQuads` で中心座標 → `Input.dispatchMouseEvent`（pressed / released）。chromedriver と同じく、他の要素に覆われていたらエラー
- **入力**：通常文字は `Input.insertText`、`Keys.*` の特殊キー（Enter, Tab, Ctrl+…）は `Input.dispatchKeyEvent`
- **フレーム**：`Page.getFrameTree` と実行コンテキスト（`Runtime.executionContextCreated`）でフレームごとに評価先を切り替える
- **ウィンドウ**：`Target.getTargets` / `Target.attachToTarget`（flatten セッション）。ウィンドウハンドル = targetId
- **アラート**：`Page.javascriptDialogOpening` を記録し、`Page.handleJavaScriptDialog` で応答
- **スクリーンショット**：`Page.captureScreenshot`
- **ファイル選択**：`DOM.setFileInputFiles`

## 優先順位（実マクロでの使用頻度）

2026-12-03 の調査で、実際のマクロ 57 件（GitHub 19 リポジトリ + Qiita 38 記事）が使っていたメンバー（件数）：

Get 49 / Start 33 / Click 28 / SendKeys 25 / Text 24 / FindElementById 22 / Wait 21 / Quit 20 /
FindElementByXPath 20 / FindElementsBy* 15 / FindElementByName 14 / Close 13 / ExecuteScript 12 /
Clear 12 / FindElementByCss 10 / Window(s) 10 / AsSelect・SelectBy* 9 / AddArgument 8 / Attribute 7 /
SwitchToWindow* 6 / IsDisplayed・IsPresent 6 / Title 6 / FindElementByClass 6 / TakeScreenshot 5 /
Keys 5 / LinkText 5 / SwitchToFrame 4 / SetPreference 4 / Timeouts 4 / AsTable 3 / SetBinary 2 /
SetProfile 1 / Alert 1 / Actions 1

全 466 メンバーのうち、この上位約 30 で実用マクロの大半がカバーできる。この順に実装する。

## マイルストーン

各段階は「受け入れ条件」を満たして初めて完了とする。

1. **.NET 4.8 化とビルド**
   - 3 つの csproj を `v4.8` に。Windows 10/11 は 4.8 を標準搭載
   - GitHub Actions（`windows-latest`）で msbuild ビルドが通る
   - 受け入れ：CI が緑、成果物 DLL と型ライブラリ（.tlb）が出る。GUID / ProgID が元と同一であることを CI で検査
2. **CdpServer 最小版**
   - `Start`, `Get`, `FindElementById`, `Click`, `SendKeys`, `Text`, `Quit`
   - 受け入れ：CI 上で PowerShell から `New-Object -ComObject Selenium.ChromeDriver` → ローカルの HTML を開いて入力・クリック・文字取得が通る。chromedriver.exe が存在しない環境で動くこと
3. **上位 30 メンバー**
   - 上の表の順に実装
   - 受け入れ：既存の `Selenium.Tests`（NUnit）のうち該当テストが CdpServer で通る。通らないものは一覧にして理由を書く
4. **実マクロ互換テスト**
   - Qiita などの代表的なマクロを VBScript に移したもの（`tests/macros/`）を、ローカル HTML に向けて実行
   - 受け入れ：選んだマクロが無修正（URL の差し替えのみ）で通る
5. **配布**
   - Inno Setup（`SeleniumBasicSetup.iss`、`PrivilegesRequired=lowest`）で管理者権限なしの導入。COM 登録は `HKCU\Software\Classes`
   - 受け入れ：管理者でないユーザーで、導入 → Excel の既存マクロが動く（ここだけは手元の Windows + Excel で確認）

## テスト

- CI は GitHub Actions の Windows ランナー。Excel はないので、COM の呼び出しは PowerShell / VBScript で行う（VBA と同じ COM 部品を通る）
- テスト用のページはリポジトリ内の HTML をローカルの HTTP サーバーで配信する。**外部サイトに接続するテストは書かない**
- Chrome と Edge の両方で回す（ランナーには両方入っている）
- 既存の `Selenium.Tests` は chromedriver 前提で書かれている。CdpServer で通すことを互換の物差しにする

## 既知の制約（利用者への説明に必ず書く）

- **Chrome 136 以降、既定のユーザープロファイルではリモートデバッグが無効**（https://developer.chrome.com/blog/remote-debugging-port ）。普段使いのプロファイルを `SetProfile` で指定してログイン状態を使い回すマクロは、この方式でも chromedriver でも動かない。別のプロファイルフォルダなら動く。Edge は未確認
- 会社のポリシー `RemoteDebuggingAllowed=Disabled` が入っている環境では、CDP もドライバ方式も止まる
- .NET Framework 4.8 が必要（Windows 10 1903 以降は標準搭載）

## ライセンスと名前

- BSD-3-Clause のまま。`LICENSE.txt` の florentbr の著作権表示は消さない。新しく書いたコードも BSD-3
- 製品名は「Selenium」を単独で含まない別名にする（Selenium は Software Freedom Conservancy のプロジェクト名）。ただし ProgID・型ライブラリ名は互換のため変えない。名前は未決定
- 上流（florentbr/SeleniumBasic）には PR を出さない。上流は 2016 年から止まっている

## 作業の決まり

- コミットは `git commit -s`（DCO）
- 1 つの PR は 1 つのマイルストーン、または 1 つのメンバー群に絞る
- CdpServer の翻訳は経路（JSON Wire のエンドポイント）単位でテストを書く
- 「動いた」と報告するときは、どのブラウザ・どのテストで確かめたかを書く。CI で確かめていないものは「未確認」と書く

## 参考

- 調査（2026-12-03）：SeleniumBasic のダウンロード累計 136 万。日本での質問は 2022 年がピークで減少中だが、2026 年に KB5127936 と .NET 3.5 の問題が発生。既存マクロを書き換えずに使えるドライバ不要の代替は存在しない（SeleniumVBA、longvh211/Chromium-Automation-with-CDP-for-VBA などは API が別物）
- KB5127936 の件：https://github.com/florentbr/SeleniumBasic/issues/299
- .NET 3.5 の扱いの変更：https://devblogs.microsoft.com/dotnet/dotnet-framework-3-5-moves-to-standalone-deployment-in-new-versions-of-windows/
- Chrome DevTools Protocol：https://chromedevtools.github.io/devtools-protocol/
