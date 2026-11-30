// App 層に共通の global using（Loomo.App.Parts/Shared/GlobalUsings.cs）に、別窓（Detach）の名前空間を足す。
// 別窓は部屋の中心にしか無いので、共通の側には書けない（その名前空間の型が無いプロジェクトでは解決できない）。
global using sk0ya.Loomo.App.Detach;
