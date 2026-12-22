# Tale of Immortal Mods（鬼谷八荒 Mod）

《鬼谷八荒》（Tale of Immortal）的 MelonLoader / IL2CPP 代码 Mod 合集，每个 Mod 都可本地安装到 `Mods/`，也可打包为创意工坊模组上传。附带在 macOS 上通过 Bridgeplay 运行游戏的安装脚本。

## Mod 列表

每个 Mod 目录下的 `preview.svg` 是创意工坊封面，上传前转成 PNG 放进模组项目：`rsvg-convert -w 1024 mods/<mod>/preview.svg -o ModProjectPreview.png`（`brew install librsvg`）。

- **水力四射加强**（[WaterBurstBoost.cs](mods/water-burst-boost/WaterBurstBoost.cs)）：仅限玩家生效；100% 触发、无限长度、穿透建筑物与单位、最低伤害为命中单位最大生命值的 1%。运行 `mods/water-burst-boost/build.sh --install` 编译并安装到游戏 `Mods/` 目录，删除 `Mods/WaterBurstBoost.dll` 即可卸载。
  - 发布到创意工坊：同「功法词条修改」的流程，构建命令换成 `mods/water-burst-boost/build.sh --workshop MOD_xxxxxx`；调试前先删除 `Mods/WaterBurstBoost.dll`。
- **交互必定成功**（[InteractSuccess.cs](mods/interact-success/InteractSuccess.cs)）：仅限玩家主动发起的 NPC 交互；索要、赠礼、切磋、双修、邀请同行，以及结拜、表白、结为道侣、拜师等关系请求，NPC 一律同意，且不再因被拒而扣好感；偷窃必定成功且不会被发现。前置条件不受影响（体力、次数、关系限制等仍按原规则判断）。运行 `mods/interact-success/build.sh --install` 编译并安装到游戏 `Mods/` 目录，删除 `Mods/InteractSuccess.dll` 即可卸载。
  - 发布到创意工坊：同「功法词条修改」的流程，构建命令换成 `mods/interact-success/build.sh --workshop MOD_xxxxxx`；调试前先删除 `Mods/InteractSuccess.dll`。
- **击杀全掉落**（[KillDropAll.cs](mods/kill-drop-all/KillDropAll.cs)）：仅限玩家击杀的 NPC；其背包中所有可掉落物品必定全部掉落且整组掉落（原版为 80% 起逐件递减概率、每组随机掉 20%–100%）。游戏标记为「死亡不掉落」的剧情/任务物品仍不掉落。运行 `mods/kill-drop-all/build.sh --install` 编译并安装到游戏 `Mods/` 目录，删除 `Mods/KillDropAll.dll` 即可卸载。
  - 发布到创意工坊：同「功法词条修改」的流程，构建命令换成 `mods/kill-drop-all/build.sh --workshop MOD_xxxxxx`；调试前先删除 `Mods/KillDropAll.dll`。
- **自动追踪**（[AutoHoming.cs](mods/auto-homing/AutoHoming.cs)）：仅限玩家；直线飞行（轨迹 10、11、15、18 等）和沿朝向飞行（轨迹 21、22、24，如灵叶术）的弹道飞出约 100 距离后以每秒 360° 转向最近的敌人（同原版绝影剑的追踪方式），命中第一个目标或追踪 4 秒后改为直线飞行。回旋（轨迹 14）、本身就追踪的（轨迹 17，如绝影剑）、弹射（轨迹 29）以及不走直线飞行的弹道（如水力四射的激光，轨迹 30）不受影响。只改单发子弹，不改全局配置，出错时该子弹退回直线飞行。运行 `mods/auto-homing/build.sh --install` 编译并安装，删除 `Mods/AutoHoming.dll` 即可卸载。
  - 发布到创意工坊：同上，构建命令换成 `mods/auto-homing/build.sh --workshop MOD_xxxxxx`。
- **功法词条修改**（[PrefixEditor.cs](mods/prefix-editor/PrefixEditor.cs)）：在功法「参悟」界面点顶部「修改词条」或任意一条词条，打开修改窗口，支持武技、绝技、身法、神通与心法。左侧列出全部词条（可添加、删除、拖动排序、全部拉满、还原），中间是该功法的合法词条池（可搜索，点击即替换），右侧调整品质（白–红）与档内数值（1%–100%）；所有改动先记在草稿里，点「保存修改」才写入，并同步刷新已装备功法属性。界面直接取用游戏本体素材，窗口打开时屏蔽大地图快捷键。运行 `mods/prefix-editor/build.sh --install` 编译并安装到游戏 `Mods/` 目录，删除 `Mods/PrefixEditor.dll` 即可卸载。
  - 发布到创意工坊：在游戏「模组编辑器」新建模组并点「编写代码」得到模组 ID（如 `MOD_xxxxxx`），运行 `mods/prefix-editor/build.sh --workshop MOD_xxxxxx`，把生成的 `MOD_xxxxxx.dll` 放进该模组项目的 `ModCode/ModMain/bin/Release/`，在编辑器里「进入游戏调试」验证后上传。调试前先删除 `Mods/PrefixEditor.dll`，否则两份同时生效。上传前删掉项目里的 `ModCode/ModMain/dll/Assembly-CSharp.dll`（编辑器为 VS 复制的 45 MB 游戏程序集，会被一起上传）。
- **逆天改命修改**（[FateEditor.cs](mods/fate-editor/FateEditor.cs)）：在「逆天改命」面板顶部加一个「修改逆天改命」按钮；每个已达到的境界（筑基起）各有一条逆天改命，可随时更换、补空或移除。界面直接取用游戏本体的宣纸底、命格牌与突破插画（运行时加载，不打包素材），支持搜索与按入门 / 进阶 / 精通筛选，选中后先看详情再确认；窗口打开时屏蔽大地图快捷键，Esc 或右键只关闭本窗口。可选列表就是原版该境界突破时的候选池（境界范围、触发条件、互斥组、入门→进阶→精通升级链都照原版），另外排除已拥有的和原版刷不出的（权重为 0）。运行 `mods/fate-editor/build.sh --install` 编译并安装，删除 `Mods/FateEditor.dll` 即可卸载。
  - 发布到创意工坊：同上，构建命令换成 `mods/fate-editor/build.sh --workshop MOD_xxxxxx`；调试前先删除 `Mods/FateEditor.dll`。

## macOS 运行指南（Bridgeplay）

通过 [Bridgeplay](https://github.com/raymondchins/Bridgeplay) 在 macOS **原生 Steam** 中直接运行正版 Steam《鬼谷八荒》（AppID `1468810`），无需安装 Windows 版 Steam，完整支持 **Steam 云存档** 与 **Steam 创意工坊代码 Mod**。

### 为什么默认安装后会启动失败

Steam 仓库（Depot `1468811`）存在两个冲突的默认值：
1. 默认安装目录包含中文字符：`steamapps/common/鬼谷八荒`。
2. 游戏根目录自带官方 Mod 加载器 **MelonLoader v0.5.4**（`version.dll` + `MelonLoader/` + `Mods/GGBH_MOD.dll`），用于加载创意工坊的 C# 代码模组（`ModCode/dll/MOD_*.dll`）。

MelonLoader v0.5.4 硬编码检查安装路径必须为纯 ASCII，遇到中文目录 `鬼谷八荒` 会直接拒绝启动，导致游戏在初始化前静默退出或无窗口挂死。（若强行用 `DLLOVERRIDES=version=b` 绕过 `version.dll`，游戏本体虽能运行，但创意工坊代码 Mod 会全部失效。）

### 环境要求

- Apple Silicon Mac（M1 及以上）
- macOS 26 及以上
- 原生 macOS Steam（已购买《鬼谷八荒》）
- [Bridgeplay](https://github.com/raymondchins/Bridgeplay)（完成 Setup Assistant 初始化，启用原生 Steam Play）

### 使用方法

1. 在原生 Steam 库中安装《鬼谷八荒》。
2. **完全退出 Steam**，然后运行本仓库脚本：
   ```sh
   chmod +x install.sh
   ./install.sh
   ```
   脚本会将 `steamapps/common/鬼谷八荒` 重命名为 `TaleOfImmortal`，并同步更新 `appmanifest_1468810.acf` 的 `installdir`。
3. 重新打开原生 Steam，点击「开始游戏」。

> **首次启动提示**：MelonLoader 首次启动会运行本地自带的 `Cpp2IL` 与 `AssemblyUnhollower` 生成托管程序集，约耗时 1–2 分钟（期间可能看到 Bridgeplay 的「Waiting for a window」提示，点 **Keep Waiting** 即可）。生成完成后会自动缓存，后续启动无需重复等待。

### 注意事项

- 若将来在 Steam 中**彻底卸载并重装**游戏，Steam 会重新建回 `鬼谷八荒` 目录，退出 Steam 后再跑一次 `./install.sh` 即可（正常版本更新与验证文件完整性不受影响）。
