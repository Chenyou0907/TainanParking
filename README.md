# 臺南智慧停車系統

[下載 Windows x64 最新版](https://github.com/Chenyou0907/TainanParking/releases/latest) · [版本沿革](CHANGELOG.md) · [歷代下載](https://github.com/Chenyou0907/TainanParking/releases)

目前版本 **v1.5.0**。在「偏好設定」按「檢查更新」比對最新正式版。舊版可另行下載，切換前請先關閉程式並備份本機資料。

以 C# 和 WPF 製作的 Windows 停車助手。從臺南市七類車位中選出目的地，查看附近使用率、比較停車費，在手機開啟導航，離場後統計每月實付金額。

![車位地圖與替代停車場](overview.png)

[期末專題報告與完整程式碼](TainanParking.pdf) · [政府資料開放平臺](https://data.gov.tw/dataset/102772)

## v1.4.0　智慧地圖與步行規劃

在車位地圖手動搜尋地標或按右鍵選點，可選 300、500、1000、3000 公尺直線範圍，並切換全螢幕（Esc 離開）。數字加「場」的群組可點擊放大。按「目前位置」才會請求 Windows 授權。僅支援臺南周邊，拒絕定位可手動選點。

地標文字送交 [Nominatim](https://nominatim.openstreetmap.org/)，請勿輸入個資。可用環境變數 TAINAN_NOMINATIM 更換服務根網址。步行按鈕將起點及終點座標送往 [FOSSGIS OSRM](https://routing.openstreetmap.de/)，道路及地圖 © OpenStreetMap contributors。路線為路網推估，不包含停車場內步行或出入口差異。

## v1.5.0　歷史分析與情境規劃

在推薦試算中調整三個權重、預算與步行上限。按「計算步行」將目的地和符合預算與半徑的直線最近至多 20 場座標送交路網服務，查詢後可用 Ctrl 選擇 2 至 5 場比較。費率或步行距離未知時不通過對應上限，條件調整後請重新計算。權重依總和正規化，雨天加分另計。

地圖時間軸回看 24 小時，取選定時點前 30 分鐘內最後一筆有效觀測，搭配目前容量、座標與篩選清單。趨勢頁用當前容量與近 24 小時資料逐點回測，以目標時間後 5 分鐘內首筆回報核對，顯示平均絕對誤差與誤差不超過兩格的比例。風險依推估格數分級。觀測保留 30 天，時段比較至少需兩個時段各有三天、每日該小時至少兩筆。

## 如何執行

Windows 10 版本 2004 或更新版本、Windows 11，使用 .NET 8 SDK。以 Visual Studio 2022 開啟 `Parking.csproj`，安裝「.NET 桌面開發」工作負載並還原 NuGet 套件後按 F5。也可以在專案根目錄執行下列指令。

```powershell
dotnet run --project Parking.csproj -c Release
```

建立包含執行環境的 Windows x64 單檔版。

```powershell
dotnet publish Parking.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

## 使用方式

1. 在停車總覽選擇一般小型車、一般機車、身障小型車、婦幼小型車、綠能小型車、大型車或身障機車。再依區域、狀態、名稱或地址篩選。非一般小型車只列出有回報正容量的場站。綠能車位不保證有充電設備。
2. 在清單或地圖點選場站，可收藏、直接導航，或以手機掃描 QR Code。導航將目的地經緯度交給 Google Maps，交通模式預設為開車，請依車種切換。附近三場按直線距離排序，點選後會清除篩選。收藏場站由已滿轉為有位時，程式會在更新後提醒。
3. 在停車總覽、車位地圖或我的收藏中按住滑鼠左鍵拖曳，滑鼠滾輪可在游標位置縮放，雙擊可放大一級。按「回到選取場站」保持目前比例並回到所選停車場。拖動時會按可見範圍載入圖磚，場站和熱圖同步移動，沿用目前的車種與篩選。切換熱圖或更新同一場站會保留位置。

   車位地圖可切換空位數字和使用熱圖。熱圖按單場使用率著色，未滿 60% 為綠，60% 至未滿 85% 為黃，85% 以上為紅。色圈可能重疊，白框內為所選場站空位，灰點為待確認。
4. 推薦試算以目前選取的場站為目的地。輸入 1 至 1440 分鐘，可選 1、3、5 公里或全市，依綜合分數、直線距離、費用或空位排序。只列同車種、可定位、有效且有位的替代場。低價排序只列可試算者。
5. 趨勢分析可切換空位折線及使用比例環圈圖。行政區排行依篩選結果加總使用中格數再除以總容量。單場推估以近一小時紀錄作線性迴歸，至少 4 個回報時間、跨度至少 10 分鐘，最後紀錄須與當前有效回報一致且在過去 10 分鐘內。推估值限制在 0 至容量，無法保證抵達時仍有車位。
6. 停車紀錄可設定 1 至 1440 分鐘提醒，開始後會固定場站和車種。關閉程式會保留起始時間，提醒僅在執行時發出。結束前可填實付整數金額，留白僅保留估算或待確認。月統計按結束月份計算，平均實付只計有填金額的紀錄。
7. 在左欄勾選資料後匯出 CSV 或 JSON。一般篩選保留勾選，切換車種清除勾選。偏好設定可切換深淺主題，調整本次自動更新與雨天加分。

## 計算與限制

- [臺南市政府交通局資料集 102772](https://data.gov.tw/dataset/102772) 依[政府資料開放授權條款第 1 版](https://data.gov.tw/license)使用。[市府 JSON 端點](https://soa.tainan.gov.tw/Api/Service/Get/91073f40-d251-42cc-9f4c-88e8937c9911)由程式預設每分鐘查詢。取得時間與場站回報時間不同。
- 超過 30 分鐘為過期。時間缺失、超前逾 5 分鐘、容量無效或空位超出合理範圍為異常。兩者不列入有效統計、歷史與推薦。有效空位為零是已滿，非零且剩 5 格以下或占比不超過 10% 是偏少。
- 基本分數為 `45/(1+公里數) + 35×min(空位/30,1) + 20/(1+費用/50)`。費率未知時費用項不加分。若啟用降雨偏好且近期市區降水量大於零，名稱含「地下」加 15 分。此為設計權重，地下場僅按名稱推定，不保證遮雨。
- 僅解析完整符合簡單按時、半小時、日上限或可明確拆分汽機車的費率。未滿一個單位進位計費，日上限依臺灣午夜分段。未明示車種的簡單費率只用於一般小型車。複雜規則及缺漏顯示待確認，依現場公告為準。
- 市區天氣來自 [Open-Meteo](https://open-meteo.com/)（[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)），固定參考點 22.99、120.20。正常更新約每 10 分鐘查詢一次，超過 45 分鐘的資料不加分。地圖 © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright)，圖磚快取七天。
- 本機資料位於 `%LOCALAPPDATA%\TainanParking`。收藏、車位歷史依車種區分，SQLite 保存上次快照、約 24 小時觀測、計時與停車紀錄。斷線時會提示並保留可用的上次資料。首次使用需要連網。

## 程式結構與驗證

| 檔案 | 負責功能 |
|---|---|
| MainWindow.xaml、MainWindow.xaml.cs、Dashboard.cs | 版面、篩選、主題、推薦、QR 視窗與通知 |
| Lots.cs、Planner.cs | 市府資料、車位狀態、匯出、費率、排序、推估、天氣與 QR 生成 |
| MapCamera.cs、Visuals.cs | 滑鼠手勢、縮放、圖磚投影、熱圖、行政區排行與 OxyPlot 圖表 |
| Store.cs、Trips.cs、TimerView.cs | SQLite、計時器、提醒與月統計 |
| Releases.cs、Package.ps1 | 版本顯示、手動檢查更新、依提交打包及產生 SHA-256 檔案清單 |
| Verification.cs | 隔離功能檢查與進階連線檢查 |

```powershell
dotnet run --project Parking.csproj -c Release -p:Verify=true -- --live
```

移除 `-- --live` 可離線執行功能檢查。連線模式另檢查天氣與市府資料。功能測試使用獨立暫存資料庫。專案套件與版本見 [Parking.csproj](Parking.csproj)，包含 OxyPlot.Wpf、QRCoder、Microsoft.Data.Sqlite 與 SQLitePCLRaw。
