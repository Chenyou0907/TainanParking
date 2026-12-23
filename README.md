# 臺南智慧停車系統

查詢臺南市一般小型車停車位，找出目的地周圍仍有空位的替代場，並將指定場站的資料另存成 CSV 或 JSON。

![車位地圖與替代停車場](overview.png)

[期末專題報告與完整程式碼](TainanParking.pdf) · [政府資料開放平臺](https://data.gov.tw/dataset/102772)

## 如何執行

Windows 10 或 11，使用 .NET 8 SDK。以 Visual Studio 2022 開啟 `Parking.csproj`，安裝「.NET 桌面開發」工作負載並還原 NuGet 套件後按 F5。也可以在專案根目錄執行下列指令。

```powershell
dotnet run --project Parking.csproj -c Release
```

建立包含執行環境的 Windows x64 單檔版。

```powershell
dotnet publish Parking.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

## 操作

1. 啟動時連線至市府。右上角為取得資料的時間，表格內為各場資料時間。可關閉每分鐘查詢或按「重新整理」。
2. 依行政區、狀態或關鍵字篩選。點選清單或地圖標記，查看地址、費率與附近三個有空位的替代場。按「導航」會開啟 Google Maps。
3. 按「收藏」後可切換「只看收藏」。在程式執行期間，連續取得的有效資料若從已滿轉為有位，就會顯示提醒。
4. 「使用比例」統計篩選內的有效場站。「空位趨勢」查詢單一場站最近 24 小時在本機累積的資料。相同場站、相同更新時間只保留一筆。
5. 左側的核取方塊控制匯出範圍。切換篩選會保留原有勾選。「全選本頁」加入全部篩選結果，「清除」取消全部勾選。確認已選筆數後按「匯出 CSV」或「匯出 JSON」。

## 資料規則與限制

- 資料由臺南市政府交通局提供，依[政府資料開放授權條款第 1 版](https://data.gov.tw/license)使用。[市府 JSON 端點](https://soa.tainan.gov.tw/Api/Service/Get/91073f40-d251-42cc-9f4c-88e8937c9911)不定期更新。程式查詢頻率不保證場站回報頻率。
- 本專案設定超過 30 分鐘為過期。資料時間缺失、超前逾 5 分鐘、容量無效或空位超出合理範圍均標為異常。兩者皆不計入有效空位、使用率、歷史及推薦。
- 有效空位為 0 代表已滿。其餘若剩 5 格以下或剩餘占比不超過 10% 則顯示偏少。推薦以所選場站為起點，從全部有效場站依直線距離排序。同距離時空位較多者優先。現場仍可能變動。
- SQLite 收藏、快照、歷史及地圖快取位於 `%LOCALAPPDATA%\TainanParking`。無法連線時會提示並保留可取得的上次資料。首次使用需連網。
- 地圖 © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright)。圖磚服務需連網。圖表採用 [OxyPlot.Wpf](https://www.nuget.org/packages/OxyPlot.Wpf/2.2.0)，資料庫採用 [Microsoft.Data.Sqlite](https://www.nuget.org/packages/Microsoft.Data.Sqlite/8.0.28)。

## 程式結構與驗證

| 檔案 | 職責 |
|---|---|
| MainWindow.xaml 與 MainWindow.xaml.cs | 介面、篩選、定時更新、對話框與收藏通知 |
| Lots.cs | 讀取及解析 JSON、狀態判斷、距離計算與匯出 |
| Visuals.cs | 地圖投影、圖磚快取、環圈圖與折線圖 |
| Store.cs | SQLite 快照、收藏與歷史紀錄 |
| Verification.cs | 隔離的測試資料與選用的即時連線檢查 |

```powershell
dotnet run --project Parking.csproj -c Release -p:Verify=true -- --live
```

移除 `-- --live` 可離線執行 11 項檢查。加上後會檢查市府回應中有無具有效座標且時間符合規則的場站。
