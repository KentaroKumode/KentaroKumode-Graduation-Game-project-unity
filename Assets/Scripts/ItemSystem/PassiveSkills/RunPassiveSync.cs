using System.Collections.Generic;
using GameLoop;

namespace ItemSystem.PassiveSkills
{
    /// <summary>
    /// RunState.ownedPassiveItems と装備中アイテムを結合して
    /// PassiveSkillManager に同期するブリッジ。
    ///
    /// 名前付き固有パッシブ（PassiveItemRegistry）は別系統で run.ownedPassiveItems から
    /// 直接駆動されるため、ここでは ItemDatabase に登録があり passiveSkills を持つアイテムだけを処理する。
    /// </summary>
    public static class RunPassiveSync
    {
        /// <summary>
        /// 戦闘開始時に呼ぶ。装備品 + ラン中所持パッシブを統合して
        /// PassiveSkillManager.RefreshActiveSkills に流す。
        /// </summary>
        public static void RefreshFromRun(RunState run)
        {
            var list = new List<CompleteItemData>();
            var db = ItemDatabase.Instance;

            // 段階式進行の対象武器（剣/斧/短剣/盾/呪い）は静的パッシブを使わず、後で動的付与する。
            string weaponId = run?.equippedWeaponId;
            bool dynamicWeapon = WeaponProgression.IsProgressionWeapon(weaponId);

            // 装備は RunState の自動装備 ID だけが持つ (旧 ItemEquipHandler 経路は 2026-10-28 削除・常に null だった)。
            CompleteItemData weaponItem = null, diceItem = null;
            if (db != null && run != null)
            {
                if (!dynamicWeapon && !string.IsNullOrEmpty(run.equippedWeaponId))
                    weaponItem = db.GetItem(run.equippedWeaponId);
                if (!string.IsNullOrEmpty(run.equippedDiceId))
                    diceItem = db.GetItem(run.equippedDiceId);
            }

            AddIfNotNull(list, weaponItem);
            AddIfNotNull(list, diceItem);

            // ラン中所持パッシブ（イベント・ボス追加報酬・ショップ購入で増える）＋〈昇華〉済み永久パッシブ（グリッド外）
            // **武器は装備枠からだけ効かせる (2026-09-20 修正)。** 購入・入手した武器も ownedPassiveItems に入るため、
            //   ここで拾うと予備武器の発動や段階式武器の二重発火が起きる。
            // 名前付き固有パッシブ（PassiveItemRegistry に登録済み）は PassiveItemManager で別経路発動するため流さない。
            if (run != null && db != null)
            {
                CollectPassives(db, run.ownedPassiveItems, list);
                CollectPassives(db, run.ascendedPassiveIds, list);
            }

            PassiveSkillManager.Instance?.RefreshActiveSkills(list);

            // 段階式進行武器: 家系＋段階(+plus)から算出したパッシブを動的に追加登録
            if (dynamicWeapon)
            {
                int plus = run?.weaponPlus ?? 0;
                foreach (var id in WeaponProgression.Compute(weaponId, plus))
                    PassiveSkillManager.Instance?.AddSkillById(id, id);   // id = 表示名 (2026-09-22)
            }
        }

        private static void CollectPassives(ItemDatabase db, List<string> ids, List<CompleteItemData> into)
        {
            if (ids == null) return;
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                var data = db.GetItem(id);
                if (data?.passiveSkills == null || data.passiveSkills.Count == 0) continue;
                if (data.category == ItemCategory.Weapon) continue;
                if (PassiveItems.PassiveItemRegistry.Get(id) != null) continue;
                into.Add(data);
            }
        }

        private static void AddIfNotNull(List<CompleteItemData> list, CompleteItemData item)
        {
            if (item != null) list.Add(item);
        }
    }
}
