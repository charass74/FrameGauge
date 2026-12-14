繁體中文遊戲效能浮窗。預設顯示在遊戲螢幕左上角，滑鼠可穿透。主面板提供最近 60 秒的 FPS、CPU 和 GPU 走勢。

| 檔案 | 使用方式 |
| --- | --- |
| `FrameGauge.exe` | Windows 10 2004 以上或 11，x64。直接執行，選擇遊戲視窗。可選用內建 PresentMon 追蹤遊戲提交的畫格。 |
| `FrameGauge-macOS-universal.dmg` | macOS 13 以上，Apple Silicon 與 Intel。掛載後將 App 拖入「應用程式」，選取遊戲並允許螢幕錄製。 |
| `FrameGauge-1.0.0-source.zip` | 完整工程原始碼、建置腳本、測試與說明。 |
| `SHA256SUMS.txt` | 上述三個檔案的 SHA-256。 |

**遊戲若遮住浮窗**，請改用無邊框全螢幕。Windows 可按 `Ctrl + Alt + F10` 切換顯示。已開啟 RTSS 遊戲內顯示時，也可試用選配的「RTSS 內嵌」。

**≈ FPS** 依所選視窗的更新時間估算，受螢幕更新率與系統擷取能力限制。CPU 和 GPU 為全機負載。無資料時顯示「—」。程式不儲存或上傳畫面。

Windows 執行檔未做發行者簽章。Mac App 使用 ad-hoc 簽章，未經 Apple 公證，首次開啟時可能出現系統提示。

[操作說明、限制與原始碼](https://github.com/charass74/FrameGauge/tree/v1.0.0)
