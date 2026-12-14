# FrameGauge

玩遊戲時，從螢幕左上角看 **FPS、CPU 和 GPU 使用率**。浮窗不接收滑鼠點擊，縮小主面板後仍會顯示。主面板保留最近 60 秒的走勢，方便比對卡頓時的負載變化。

[下載最新版](https://github.com/charass74/FrameGauge/releases/latest) · [Windows EXE](https://github.com/charass74/FrameGauge/releases/download/v1.0.0/FrameGauge.exe) · [macOS DMG](https://github.com/charass74/FrameGauge/releases/download/v1.0.0/FrameGauge-macOS-universal.dmg) · [工程 ZIP](https://github.com/charass74/FrameGauge/releases/download/v1.0.0/FrameGauge-1.0.0-source.zip)

<img src="assets/dashboard.png" alt="FrameGauge 主面板，含遊戲選單、FPS、CPU、GPU 走勢與浮窗設定。數據為示意。" width="510">

## Windows

1. 在 Windows 10 版本 2004 以上或 Windows 11 x64，直接執行 **FrameGauge.exe**。程式使用系統的 .NET Framework 4.8，沒有安裝程式。
2. 開遊戲，按面板的重新整理按鈕，再從「遊戲視窗」選擇實際遊戲。若選到啟動器或瀏覽器，請改選正在繪製畫面的視窗。
3. 切回遊戲。浮窗會跟著遊戲所在的螢幕。可開啟「只看 FPS」，或按 **Ctrl + Alt + F10** 隱藏與恢復浮窗。如果快捷鍵被占用，仍可從主面板切換。

**要量遊戲提交的幀率**，請按「啟用 PresentMon」並允許以系統管理員身分重新開啟。若帳號已有追蹤權限，啟動時會直接使用 PresentMon。切回遊戲即可自動追蹤，也能從清單鎖定視窗。在同一個程式有多條交換鏈時，只取近期最活躍的一條。

**沒有管理員權限**，可直接指定遊戲視窗。程式優先使用已在執行的 RivaTuner Statistics Server（RTSS）所提供的幀率，否則使用 Windows Graphics Capture 估算該視窗更新率。系統可能會在擷取的視窗外顯示邊框。切回「自動跟隨前景程式」即可停止視窗擷取。沒有 PresentMon 或 RTSS 時，自動模式只顯示全機負載，請手動選擇視窗。

## macOS

1. 使用 macOS 13 或以上版本，支援 Apple Silicon 和 Intel。開啟 **FrameGauge-macOS-universal.dmg**，把 FrameGauge 拖到 Applications，從「應用程式」啟動。
2. 按「選擇遊戲視窗」，依系統提示允許螢幕錄製。若系統要求重新啟動 App，重開後再選一次。只看 CPU 和 GPU 不需要擷取權限。
3. 從清單選取遊戲以統計視窗更新率。按「停止監測」可結束視窗擷取。關閉面板後仍可從選單列的波形圖示開啟面板、切換浮窗或退出程式。

## 浮窗被遮住時

- 優先使用 **無邊框全螢幕** 或視窗化。獨佔全螢幕、受保護內容和部分遊戲可能阻擋外部浮窗或擷取。
- Windows 若已有 RTSS，且該遊戲允許其遊戲內顯示，可開啟「RTSS 內嵌」。取得對應遊戲的 RTSS 幀率後，FrameGauge 會改用 RTSS 顯示數字。位置與樣式依 RTSS 的全域設定，其他使用 RTSS 的遊戲也會顯示這組數字。沒有可用欄位或未偵測到支援時保留桌面浮窗。取消勾選即可恢復原本的左上角位置。
- RTSS 是選用功能，需自行安裝並依遊戲規定使用。FrameGauge 不會安裝 RTSS、變更其設定或將程式碼載入遊戲。
- 顯示「—」代表尚無有效資料。請檢查遊戲是否縮小、視窗是否靜止或已重建，然後重新整理並選取。硬體或驅動程式未提供 GPU 計數器時也會顯示「—」。

## 讀數怎麼算

| 指標 | 來源及範圍 |
| --- | --- |
| FPS | Windows 以 [PresentMon](https://github.com/GameTechDev/PresentMon/blob/v2.6.1/README-ConsoleApplication.md) 的畫格提交間隔計算每秒提交數，或使用 RTSS 的量測週期。含丟棄畫格時可能高於實際顯示幀率。 |
| ≈ FPS | 以所選視窗的畫格時間戳估算每秒更新次數。Windows 使用 Graphics Capture，Mac 統計 [ScreenCaptureKit 完整新畫格](https://developer.apple.com/documentation/screencapturekit/scframestatus/complete)。螢幕更新率、畫面合成、擷取節流或靜止畫面都會影響結果。 |
| ms / 幀 | 1000 除以目前 FPS，表示每次更新的平均間隔。 |
| CPU | Windows 以 GetSystemTimes 的非閒置時間差計算，Mac 使用 Mach 的 CPU ticks，顯示系統整體負載。 |
| GPU | Windows 先依顯示卡與實體引擎合計各程式的使用率，再取[最忙的引擎](https://devblogs.microsoft.com/directx/gpus-in-the-task-manager/)。Mac 取 IOKit 回報的最高裝置使用率，依機型和驅動支援情況而定。 |

## 隱私及發行資訊

程式在本機計算，無需登入。視窗擷取模式接收縮小或裁切的畫面緩衝區，讀取時間資訊後即釋放。程式不錄音、不儲存遊戲影像，也不上傳視窗標題或讀數。一般使用不會輸出紀錄檔。

Windows 版內含 [Intel PresentMon 2.6.1](https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.1) 和其 [MIT 授權文字](Windows/PresentMon-LICENSE.txt)。使用時會把輔助程式解到獨立暫存目錄，核對 SHA-256，再啟動本次追蹤。正常結束時會停止自己的追蹤並清理暫存檔。

Windows 執行檔未做發行者簽章。Mac App 採 ad-hoc 簽章，未經 Apple 公證。首次開啟時系統可能提示或阻擋。下載後可對照 [SHA256SUMS.txt](https://github.com/charass74/FrameGauge/releases/download/v1.0.0/SHA256SUMS.txt)，或從下列工程自行建置。

## 從原始碼建置

**Windows** 使用 64 位元 PowerShell、Windows 內建 .NET Framework 編譯器和 Python 3。建置腳本會下載指定版本的 PresentMon，測試時會另下載官方範例 ETL，兩者均核對 SHA-256。可使用 `-Python` 指定 Python 路徑。

```powershell
.\scripts\build-windows.ps1 -Test
```

輸出在 `dist\FrameGauge.exe`。加上 `-BorderlessTest` 會短暫開啟無邊框全螢幕測試視窗，驗證浮窗層級和滑鼠穿透。若有 ETW 追蹤權限，加上 `-LiveTest` 可建立 D3D11 測試視窗，比對 PresentMon 讀數和實際提交頻率。在有圖形桌面的電腦也可從可寫入的測試資料夾執行 `FrameGauge.exe --exercise`，以程式自己的動態視窗驗證擷取模式並輸出面板與浮窗的 PNG。

**macOS** 需要 Xcode、macOS SDK、Python 3 及可用的圖形桌面。腳本會分別編譯 arm64 和 x86_64，合併、簽署、測試，並重新掛載 DMG 檢查內容。

```sh
bash scripts/build-mac.sh --smoke-test
```

輸出在 `dist/FrameGauge-macOS-universal.dmg`。建置腳本與兩個平台的工程、測試均包含在原始碼 ZIP。GitHub Actions 的一般推送只建置和測試，發行步驟僅在主分支手動選擇 publish 時執行。
