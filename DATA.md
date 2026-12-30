# 資料與授權

政府資料使用[政府資料開放授權條款第 1 版](https://data.gov.tw/license)。以下連結提供各機關原始資料說明。程式採用臺灣當地時間，下載時間不替代回報時間。

- [臺南市政府交通局](https://data.gov.tw/dataset/102772)提供分車種空位。
- [臺北市交通資料](https://data.gov.tw/dataset/128435)以停車場代碼連接 XML 場站與剩餘車位，時間取動態檔 UPDATETIME。
- [新北場站](https://data.gov.tw/dataset/122955)與[剩餘車位](https://data.gov.tw/dataset/122902)以 ID 串接。無回報時間者不計入即時統計。雙北的 TWD97 TM2 121 座標轉為經緯度。
- [桃園停車資訊](https://data.gov.tw/dataset/25940)採用 XML 的總格數、剩餘格數與檔案更新時間。
- [高雄停車場](https://data.gov.tw/dataset/46944)僅使用登記資料，未收錄空位。
- [內政部國土測繪中心縣市界](https://data.gov.tw/dataset/7442)採用 COUNTY_MOI_1140318 圖資作縣市歸類。Regions.json 為簡化外環（經度、緯度），定位遇到內含的臺北市及嘉義市時優先判定內層。邊界附近可能有誤差。

- [臺北市政府交通局 YouBike 2.0](https://data.gov.tw/dataset/137993) 依 sno 區分，使用 infoTime、act、available_rent_bikes、available_return_bikes 與座標。超過 15 分鐘或未啟用不顯示可借還數。
- 臺北 ChargingStation、桃園 chargingSpaces 為來源的充電設施登記值。該數值無法確認插頭規格、車種、營運及即時使用情況。

## 開放街圖

ParkingPlaces.json 與 TransitB.json、TransitY.json、TransitE.json 為獨立開放資料庫，© [OpenStreetMap contributors](https://www.openstreetmap.org/copyright)，依 [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/) 分享，相同授權適用其衍生資料庫。可從本版原始碼下載完整 JSON。政府 API、程式與開放街圖資料分別提供。

使用 [Geofabrik 臺灣摘錄](https://download.geofabrik.de/asia/taiwan.html)（HTTP 最後修改日 2026-12-22 UTC），選取 amenity=parking 節點及封閉範圍的代表點，排除標為私人、禁止、顧客、許可、住戶、路邊及禁汽車等項目。以縣市分組，欄位依序為 OSM 識別碼、緯度、經度、名稱、道路。沒有名稱時顯示識別碼。B 為有名稱或營運者的公車站點，Y 為 bicycle_rental 中品牌或名稱符合 YouBike、Ubike、微笑單車的站點，E 為 charging_station（含機車換電等設施）。三者沿用相同欄位，未收錄即時班次或設備狀態。位置可能重複、缺漏或變動，不代表合法可停、入口、現在營業或仍有空位。

## v4.2.0　停車資料與 TDX

[交通部 TDX](https://tdx.transportdata.tw/) 以 OAuth2 client credentials 連接 OffStreet CarPark 及 ParkingAvailability。只在介面驗證通過後對指定縣市使用，依 CarParkID 與汽車類別處理，缺格數或無時間不採計。此版開發環境未持有金鑰，僅以合成回應核對欄位。[嘉義市公有路外停車場](https://data.gov.tw/dataset/52317)摘錄名稱、地址及可辨識座標，供獨立參考。

## v4.3.0　多路線與抵達時間

[高公局路段](https://tisvcloud.freeway.gov.tw/history/motc20/Section.xml)、[路速 37658](https://data.gov.tw/dataset/37658)、[攝影機 37665](https://data.gov.tw/dataset/37665)以路段編號、方向與里程關聯。OSRM 由 routing.openstreetmap.de 提供，路網 © OpenStreetMap contributors。

## v4.4.0　道路影像與交通警示

[警廣即時路況 15221](https://data.gov.tw/dataset/15221)、[觀光署活動 7778](https://data.gov.tw/dataset/7778)、高公局影像 37665。點選後以系統瀏覽器開啟攝影機串流，無錄影。災情由文字篩選，並非官方警戒分級。

## v4.5.0　停車費省錢助手

沿用各停車資料來源的費率與使用者自訂條件。距離為球面直線距離。僅適用能解析的完整單一費率，無法確定的價格不排名。

## v4.6.0　大眾運輸與碳排比較

[新北站位 123091](https://data.gov.tw/dataset/123091)及[路線 123112](https://data.gov.tw/dataset/123112)按代碼整理為 BusStops.json，連接[到站預估 122907](https://data.gov.tw/dataset/122907)，依秒解讀原值，沒有來源時間，不當作即時保證。Rail.json 取 Geofabrik 同期臺灣站點節點及營運者標籤，© OpenStreetMap contributors，依 ODbL 1.0 提供。碳排係數由使用者自行輸入。

## v4.7.0　電動車補能

[國道服務區設備 151729](https://data.gov.tw/dataset/151729)、[小型車停車區座標 46801](https://data.gov.tw/dataset/46801)。Chargers.json 僅配對同名與同方向的服務區，以停車區座標作導航參考。TDX 縣市資料為 170220、170222、170223、170224，無授權時不顯示充電槍動態。本版未取得授權實測。

## v4.8.0　抵達機率與停車備案

使用本機近 30 天同時段有效觀測，按天等權估計歷史有位率。預測為短期線性迴歸，沒有實際到場成功標籤。滿位提示只在程式執行且所選場站有更新時運作。

## v4.9.0　個人通勤儀表板

儀表板只依本機停車紀錄統計已結束且填實付金額的支出。週一到週五依臺灣時間提醒，不判斷國定假日。找車導航將使用者儲存的停車座標交由 Google 地圖。

## v5.0.0　臺灣智慧交通平台

TDX 容量也可比對靜態 Spaces 陣列中唯一同車種的筆數，已用模擬資料檢查，尚未實測授權回應。

統一搜尋在本機比對目前車種已載入的停車場、全臺 OSM 停車及交通位置、軌道站點與有對應位置的國道設備。僅在空位通過數量與時間檢查時列出剩餘格數。國道停車區座標是參考點。選擇結果後可載入該區資料與底圖。傳入 AI 輸入框不會直接提交查詢，語音使用 Windows 辨識服務。

## v5.6.0　旅遊與周邊服務

點選「搜尋周邊」才將中心點座標、半徑和分類送到 [Overpass API](https://overpass-api.de/)，使用 OpenStreetMap 的 tourism、amenity 與 opening_hours 標籤。最多取 200 筆再依直線距離篩選，可能缺漏。© OpenStreetMap contributors，ODbL 1.0。

## v5.1.0 至 v6.0.0　模型、行程與資料品質

- 本機分類可使用 Qwen 官方 GGUF [0.6B](https://huggingface.co/Qwen/Qwen3-0.6B-GGUF)、[4B](https://huggingface.co/Qwen/Qwen3-4B-GGUF) 或 [8B](https://huggingface.co/Qwen/Qwen3-8B-GGUF)，搭配 [llama.cpp b13640](https://github.com/ggml-org/llama.cpp/releases/tag/b13640) Windows x64 CPU 或 Vulkan 引擎。版本、位元組數與 SHA-256 詳見 ModelDesk.cs 與 LocalModel.cs。發布包沒有內附模型、API 金鑰或個人資料庫。
- 出發規劃使用 Nominatim、OSRM 及手填分鐘。車庫尺寸、場站限制、能源單價、通行費、轉乘費與提醒時間由使用者輸入。降水取自 [Open-Meteo](https://open-meteo.com/)，採 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)。
- 手機地圖採 [OpenStreetMap](https://www.openstreetmap.org/copyright) 圖磚，標記停車場或電腦目前選取的場站。配對網頁只在點擊開啟底圖後載入圖磚。步行導航交由 Google 地圖。
- 回測及排行依本機觀測，報告示範的 14 天人工資料僅供介面及計算測試。情境模擬以甲、乙、丙三個虛構場站試算，主程式的即時統計不採用這些數據。
- 資料品質頁顯示這次載入範圍的各縣市資料集、連線狀態、有效比例與最新一筆回報時間。連線成功只表示取得資料，最新一筆有效也不能代表其餘場站。

## v6.1.0　手機外出

手機外出檔內嵌選取的場名和座標，請留意分享對象。網頁版將場名與座標放在網址片段，初次 HTTPS 請求不傳送該片段。公開網站的主機仍會收到一般連線資訊。外出功能不傳送桌面配對碼、計時、照片或車格給網站。選擇導航時會將目的地座標交給 Google 地圖。

手機瀏覽器在本機儲存一筆停車紀錄和一張壓縮照片。選擇定位時才要求權限，定位精度超過 100 公尺或不在程式座標範圍內就保留原目標。離場確認後清除手機紀錄，行事曆中的事件須另行移除。
