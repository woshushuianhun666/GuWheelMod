#nullable enable
// 古人召唤的共用入口（2026-11-28 第 2 轮抽取，第 3 轮改造为「扮演游玩角色」）。
// 卡牌「仙道杀招 前有古人」与抽奖的「召唤」档都调这里，只保留一份召唤链，避免副本漂移。
//
// 官方召唤顺序（本体 Wuppy.cs:132-140 同款）：
//   cs.CreateCreature → CreatureCmd.SetMaxHp → SetCurrentHp → PlayerCmd.AddPet
// ⚠ 绝对不要在这条链里显式调 CreatureCmd.Add：PlayerCmd.AddPet 内部已经是
//   AddPetInternal + CreatureCmd.Add（PlayerCmd.cs:248-256），提前 Add 会让 AddPet 里
//   第二次 AddCreature 抛 "Creature is already in this combat"，召唤直接失败。
//
// 第 3 轮需求（用户原话）：「召唤助战，是召唤游玩角色，比如铁甲战士，静默猎手等……
// 召唤的古人血量上限和你当前游玩的角色血量上限一致。」
// ⇒ 召唤前抽一次扮演对象（受选角色界面勾选控制，见 GuAssistSelect.cs），
//   并把主人的生命上限写进壳的初值。
using Godot;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuGurenSummon
{
    /// <summary>
    /// 召唤一位古人。已有存活古人时**不重复召唤**，改为给它加一层代打（对齐银狼"已存在就强化"分支）。
    /// 非战斗期直接返回 false。
    /// </summary>
    internal static async Task<bool> SpawnAsync(Player owner)
    {
        try
        {
            ICombatState? cs = owner?.Creature?.CombatState;
            if (cs is null || owner is null) return false;

            var ctx = new ThrowingPlayerChoiceContext();
            int hostMaxHp = HostMaxHp(owner);

            // ★★2026-12-15 第190轮（用户：「前有古人召唤数量没有上限限制」）：
            //   原来这里是「已有一个存活古人 ⇒ 只给第一只加打牌配额然后 return true」，
            //   所以场上永远只有一只古人 —— **真正拦住数量的闸就在这 13 行**，
            //   不在 GuGurenShadow.MaxShadows（那只管 Create() 里的影子注册表）。
            //   本体侧证据：PlayerCombatState.Pets 是 **List**（PlayerCombatState.cs:30），
            //   AddPetInternal 只做「不在表里才加」的去重（:257），全程没有数量判断
            //   ⇒ 本体本身允许一个玩家同时挂多只宠物 ⇒ 放开是安全的。
            //   ⇒ 改为：每次打出都**新建一只**，只把当前只数打进日志，不做任何限制。
            int aliveCount = CountAliveGuren(owner);
            if (aliveCount > 0)
                GD.Print("[古人] 场上已有 " + aliveCount + " 位古人，再召唤一位（不设上限）");

            GuAssistLook look = GuAssistCandidates.Pick(owner);
            MonsterModel mutable = ModelDb.Monster<GuGurenPet>().ToMutable();
            if (mutable is GuGurenPet shell)
            {
                string entry = (look.Character?.Id.Entry ?? look.Monster?.Id.Entry ?? "").Trim();
                shell.SetLook(look.Character is not null ? "char" : "mon", entry, hostMaxHp);
            }

            Creature guren = cs.CreateCreature(mutable, owner.Creature.Side, null);
            int hp = hostMaxHp > 0 ? hostMaxHp : GuGurenPet.FallbackHp;
            await CreatureCmd.SetMaxHp(guren, hp);
            await CreatureCmd.SetCurrentHp(guren, hp);
            await PlayerCmd.AddPet(guren, owner);

            // ═══════════════════════════════════════════════════════════════════
            // ★★2026-12-17 第198轮（用户：「召唤出来的尊者怪物为什么没有尊者的所有 BUFF 和九转修为」）
            //
            // 九转修为这一半，靠 GuEconomyPatch.GuMonsterRank.IsZunzhe 换成
            // GuGurenRules.LooksLikeZunzhe 已经自动生效 —— 上面那行 AddPet 内部会走
            // CreatureCmd.Add → Hook.AfterCreatureAddedToCombat → GuEcoMonsterRankPatch，
            // 而 SetLook 在 :54 已经先写好，所以那一刻判据能认出「本次扮演的是尊者」
            // ⇒ 修为 9 转 / 道痕 500000~999999999 / 四属性 9 层 全部按尊者档发放。
            //
            // 剩下两半本体不会替我们做，必须在这里显式补：
            //   ① 守护子集（无实体/人工制品/外壳9层/难以杀灭9999999层）
            //      —— 走 EnsureGurenSubsetAsync 而不是 EnsureAllAsync，因为常驻守护的 Strike
            //      会击杀出牌的玩家，不能挂到自己宠物身上（理由见该方法注释）。
            //   ② 登场被动 —— 原来只在 GuZunzheMonsterBase.AfterAddedToRoom() 里按"自己"挂载，
            //      壳类走不到那条路 ⇒ 用拆出来的 ApplyAllTo(召唤体, 扮演的尊者) 补上。
            //
            // 整段包 try/catch：补挂失败只影响 BUFF 数量，绝不能让召唤本身失败。
            // ═══════════════════════════════════════════════════════════════════
            try
            {
                if (look.Monster is GuZunzheMonsterBase gs && gs.IsZunzhe)
                {
                    await GuZunzheGuardRefill.EnsureGurenSubsetAsync(guren);
                    await GuZunzhePassiveLoader.ApplyAllTo(guren, look.Monster);
                    // ★ MonsterModel 没有 Name 属性（那是 Creature 上的），头顶名走 Title（:54 virtual，
                    //   返回 LocString）。日志只要一个可定位的标识，用 Id.Entry 最稳，也避免多打一次本地化。
                    GD.Print("[古人][尊者] 已按「" + look.Monster.Id.Entry + "」补挂守护与登场被动");
                }
            }
            catch (Exception e)
            {
                GD.PrintErr("[古人][尊者] 补挂失败（不影响召唤）: " + e.Message);
            }

            // 第 9 轮核心：助战不再靠力量自动替你打手牌，而是建一个"影子玩家"持有它自己的牌库，
            // 点它的身体就替它打一张（机制与代码取自银狼模组的召唤助战）。
            GuGurenShadow? created = null;
            try
            {
                created = GuGurenShadow.Create(owner, guren, look.Character ?? owner.Character);
            }
            catch (Exception e)
            {
                GD.PrintErr("[古人] 助战牌库建立失败: " + e.Message);
            }
            if (created is not null)
            {
                // ★第202轮：原来这里同帧同步 Attach，取不到 NCreature 节点就静默 return（零日志）
                // ⇒ 点击视图没挂上 ⇒ 既不响应点击、也拿不到自动连打的每帧驱动。
                // 改为延迟重试挂载（内部最多 8 次，成功/失败都打日志）。
                _ = GuGurenClickView.AttachSoonAsync(created, guren);
            }

            // 出场淡入（照 OstyCmd.cs:66-71）
            NCreature? node = NCombatRoom.Instance?.GetCreatureNode(guren);
            if (node is not null)
            {
                node.Modulate = Colors.Transparent;
                Tween tw = node.CreateTween();
                tw.TweenProperty(node, "modulate", Colors.White, 0.35f).SetDelay(0.1f);
            }

            // ★2026-12-17 第201轮（用户：「前有古人召唤出来的怪物都出屏幕外了」）：
            //   本体两种宠物都**显式给自己定位**（Osty → ScaleAndPositionOsty，Wuppy → PositionWuppy），
            //   我们走裸 AddPet 通道，没人设位置也没人缩放 ⇒ 立绘按被扮演怪物原尺寸压在屏幕左边界外。
            //   这里补上「站到主人右侧 + 按包围盒缩进屏幕」，延迟两帧做（节点/立绘要建完才量得准）。
            _ = GuGurenGuard.PlaceSoonAsync(owner);

            GD.Print("[蛊界] 古人召唤成功（owner " + owner.NetId + "，扮演 "
                + (look.Character?.Id.Entry ?? look.Monster?.Id.Entry ?? "?") + "，上限 " + hp + "）");
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("[蛊界] 古人召唤失败: " + e.Message);
            return false;
        }
    }

    /// <summary>
    /// 场上还活着几位古人（只用于日志，不做任何限制）。取不到当 0。
    /// ★2026-12-15 第190轮新增，配合「召唤数量不设上限」。
    /// </summary>
    private static int CountAliveGuren(Player owner)
    {
        try
        {
            var pets = owner.PlayerCombatState?.Pets;
            if (pets is null) return 0;
            int n = 0;
            foreach (Creature p in pets)
            {
                try { if (p is { IsAlive: true } && p.Monster is GuGurenPet) n++; }
                catch { }
            }
            return n;
        }
        catch { return 0; }
    }

    /// <summary>主人（玩家单位）当前的生命上限，取不到时给保底值（0 血单位会被当场当死亡移除）。</summary>
    private static int HostMaxHp(Player owner)
    {
        try
        {
            int hp = owner.Creature?.MaxHp ?? 0;
            if (hp > 0) return hp;
        }
        catch (Exception e) { GD.PrintErr("[蛊界] 读取主人血量上限失败: " + e.Message); }
        return GuGurenPet.FallbackHp;
    }
}
