# ゲーム仕様書

- バージョン: 1.0
- 基準日: 2026-12-06
- ゲーム名称: 未定
- ステータス: 基本仕様確定
- 対象技術: Unity / C# / Windows

本ディレクトリは、統合版のゲーム仕様書を機能領域ごとに分割したものです。
実装時は各領域の仕様書を正本とし、数値や方式が未確定の項目は
[未確定事項](13-open-issues.md)で管理します。

## 仕様書一覧

| 文書 | 内容 |
| --- | --- |
| [01-game-overview.md](01-game-overview.md) | コンセプト、基本ルール、ゲームサイクル |
| [02-player.md](02-player.md) | プレイヤー状態、移動、HP、スタミナ、外見 |
| [03-combat.md](03-combat.md) | 攻撃、防御、回避、ダメージ、衝突 |
| [04-weapons-equipment.md](04-weapons-equipment.md) | 打刀、脇差、装備、武器スキン |
| [05-death-respawn.md](05-death-respawn.md) | 死亡、ロビー帰還、再接続位置、キル判定、任意死亡 |
| [06-progression-rewards.md](06-progression-rewards.md) | ランク、戦績、KP、ランキング、スキン、課金 |
| [07-world-and-facilities.md](07-world-and-facilities.md) | マップ、環境、NPC、飲食店 |
| [08-social-and-moderation.md](08-social-and-moderation.md) | フレンド、組織、ブロック、通報、名前 |
| [09-online-and-backend.md](09-online-and-backend.md) | サーバー、接続、同期、ログアウト、永続データ |
| [10-ui-audio-graphics.md](10-ui-audio-graphics.md) | HUD、メニュー、グラフィック、サウンド、設定 |
| [11-non-functional-requirements.md](11-non-functional-requirements.md) | 性能、可用性、監視、セキュリティ、テスト |
| [12-mvp-and-roadmap.md](12-mvp-and-roadmap.md) | MVP範囲、受入目標、対象外、開発工程 |
| [13-open-issues.md](13-open-issues.md) | 未確定事項の一覧 |
| [14-mvp-implementation.md](14-mvp-implementation.md) | MVPの起動、操作、実装構成、暫定調整値 |
| [15-mvp-test-plan.md](15-mvp-test-plan.md) | 自動試験結果と実機受入手順 |

## 仕様の優先順位

1. 各機能領域の仕様書に記載された確定仕様
2. `13-open-issues.md` で決定済みに更新された事項
3. 詳細設計・プロトタイプで得られた決定事項

仕様間に矛盾が生じた場合は、関連文書を同時に更新し、変更履歴に理由を残します。

## 共通用語

| 用語 | 定義 |
| --- | --- |
| MVP | 最大8人で剣戟とオンライン同期を検証する最小実用版 |
| PK | プレイヤーが別のプレイヤーを攻撃・撃破すること |
| KP | キルで獲得し、主にスキンの購入・解放に使うポイント |
| キルストリーク | 死亡またはログアウトまで継続する連続キル数 |
| 致命傷 | HP残量にかかわらず死亡を成立させる部位・命中条件 |
| セーフゾーン | 攻撃と被攻撃が無効になる領域。初期仕様では飲食店内のみ |
| サーバー権威型 | ゲームサーバーがゲーム状態と判定の正となる方式 |

## 変更履歴

| バージョン | 日付 | 内容 |
| --- | --- | --- |
| 1.0 | 2026-12-06 | 統合仕様書を領域別文書へ分割 |
