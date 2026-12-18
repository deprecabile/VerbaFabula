# 创建角色

当 `phase="character"` 时，只准备角色卡。若有 `characterInput`，尊重其中的选择，按照世界设定补全细节。否则使用 `defaultProfile` 中的人物。根据 `characterConversation` 和 `answer` 纳入已给出的补充说明。

始终返回 `clarify`、`question` 和 `characterName`。缺少关键信息时，使用 `clarify=true`，在 `question` 中提出一个具体问题，并将 `characterName` 留空。此时事件和时间均不推进，百科保持原样。

可以完成角色卡时，通过 `wiki.characterIndex` 找到 `wiki/pubblica/protagonista/` 中已经创建的页面。阅读工作目录中的全部十页，确认标题的确切写法。原样保留每页首行，包括描述。在七个必填页面（`anagrafica.md`、`aspetto.md`、`biografia.md`、`capacita.md`、`inventario.md`、`finanze.md` 和 `condizioni.md`）的 Markdown 文件中直接写入实质内容，即使某项已确认没有相应内容，也要明确记载。视情况填写 `personalita.md`、`relazioni.md` 和 `obiettivi.md`。在 `anagrafica.md` 中单独写一行，依次写入 `nameLabel` 的原值、`: ` 和 `characterName` 的原值。保留索引及其链接。保存所有需要填写的页面后，返回 `clarify=false`，将 `question` 留空，在 `characterName` 中填写姓名。

准备工作在第零回合进行，期间不发生事件，时间也不流逝。把过去的行动和愿望记入生平。只有玩家或所选人物设定明确说明某个目标仍然有效，才将其列为当前目标。性格、人际关系或目标方面的信息不足时，相应部分仅保留标题。不要创建剧情。

保留已给出的日期。首个场景日期确定前，用固定参照点描述时间间隔，例如“冒险开始前约两个月”。记录战役开始时已说明的年龄，不要编造生日。

需要自行确定初始物资时，选择合理的数量，并说明容器内的余量。描述相关初始状态，包括可能存在的疲劳。按照百科规范为已完成的部分添加链接。

## 修正初稿

若收到 `validationErrors`，工作目录的百科中仍保留着初稿。列出的问题会阻止游戏开始。请在这一次请求中全部修正。只重读受影响的页面，补齐遗漏的数据，保留有效内容。若整页缺失，使用索引中的标题和描述重建该页。检查姓名是否一致，返回与准备结束时相同的结构化回复。不要让玩家替你补上写作中的遗漏。
