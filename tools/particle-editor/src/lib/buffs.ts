// SPDX-License-Identifier: BSD-2-Clause

/**
 * Buff icon names a buff binding can use, as the client names them (BuffIconType in
 * src/ClassicUO.Client/Game/Data/BuffTable.cs). A test keeps this list in step with that enum.
 */
export const BUFF_NAMES: readonly string[] = [
  'DismountPrevention', 'NoRearm', 'NightSight', 'DeathStrike', 'EvilOmen', 'HonoredDebuff', 'AchievePerfection', 'DivineFury',
  'EnemyOfOne', 'HidingAndOrStealth', 'ActiveMeditation', 'BloodOathCaster', 'BloodOathCurse', 'CorpseSkin', 'Mindrot', 'PainSpike', 'Strangle',
  'GiftOfRenewal', 'AttuneWeapon', 'Thunderstorm', 'EssenceOfWind', 'EtherealVoyage', 'GiftOfLife', 'ArcaneEmpowerment', 'MortalStrike',
  'ReactiveArmor', 'Protection', 'ArchProtection', 'MagicReflection', 'Incognito', 'Disguised', 'AnimalForm', 'Polymorph', 'Invisibility',
  'Paralyze', 'Poison', 'Bleed', 'Clumsy', 'FeebleMind', 'Weaken', 'Curse', 'MassCurse', 'Agility', 'Cunning', 'Strength', 'Bless', 'Sleep',
  'StoneForm', 'SpellPlague', 'Berserk', 'MassSleep', 'Fly', 'Inspire', 'Invigorate', 'Resilience', 'Perseverance', 'TribulationTarget',
  'DespairTarget', 'FishPie', 'HitLowerAttack', 'HitLowerDefense', 'DualWield', 'Block', 'DefenseMastery', 'DespairCaster', 'Healing',
  'SpellFocusingBuff', 'SpellFocusingDebuff', 'RageFocusingDebuff', 'RageFocusingBuff', 'Warding', 'TribulationCaster', 'ForceArrow', 'Disarm',
  'Surge', 'Feint', 'TalonStrike', 'PsychicAttack', 'ConsecrateWeapon', 'GrapesOfWrath', 'EnemyOfOneDebuff', 'HorrificBeast', 'LichForm',
  'VampiricEmbrace', 'CurseWeapon', 'ReaperForm', 'ImmolatingWeapon', 'Enchant', 'HonorableExecution', 'Confidence', 'Evasion', 'CounterAttack',
  'LightningStrike', 'MomentumStrike', 'OrangePetals', 'RoseOfTrinsic', 'PoisonImmunity', 'Veterinary', 'Perfection', 'Honored', 'ManaPhase',
  'FanDancerFanFire', 'Rage', 'Webbing', 'MedusaStone', 'TrueFear', 'AuraOfNausea', 'HowlOfCacophony', 'GazeDespair', 'HiryuPhysicalResistance',
  'RuneBeetleCorruption', 'BloodwormAnemia', 'RotwormBloodDisease', 'SkillUseDelay', 'FactionStatLoss', 'HeatOfBattleStatus', 'CriminalStatus',
  'ArmorPierce', 'SplinteringEffect', 'SwingSpeedDebuff', 'WraithForm', 'CityTradeDeal', 'HumilityDebuff', 'Spirituality', 'Humility',
  'Rampage', 'Stagger', 'Toughness', 'Thrust', 'Pierce', 'PlayingTheOdds', 'FocusedEye', 'Onslaught', 'ElementalFury',
  'ElementalFuryDebuff', 'CalledShot', 'Knockout', 'SavingThrow', 'Conduit', 'EtherealBurst', 'MysticWeapon', 'ManaShield', 'AnticipateHit',
  'Warcry', 'Shadow', 'WhiteTigerForm', 'Bodyguard', 'HeightenedSenses', 'Tolerance', 'DeathRay', 'DeathRayDebuff', 'Intuition',
  'EnchantedSummoning', 'ShieldBash', 'Whispering', 'CombatTraining', 'InjectedStrikeDebuff', 'InjectedStrike', 'UnknownTomato',
  'PlayingTheOddsDebuff', 'DragonTurtleDebuff', 'Boarding', 'Potency', 'ThrustDebuff', 'FistsOfFury', 'BarrabHemolymphConcentrate',
  'JukariBurnPoiltice', 'KurakAmbushersEssence', 'BarakoDraftOfMight', 'UraliTranceTonic', 'SakkhraProphylaxis', 'Sparks', 'Swarm', 'BoneBreaker',
  'Unknown2', 'SwarmImmune', 'BoneBreakerImmune', 'UnknownGoblin', 'UnknownRedDrop', 'UnknownStar', 'FeintDebuff', 'CaddelliteInfused',
  'PotionGloriousFortune', 'MysticalPolymorphTotem', 'UnknownDebuff'
];

const LOWER = new Set(BUFF_NAMES.map((n) => n.toLowerCase()));
const NUMBER = /^\s*(0x[0-9a-f]+|\d+)\s*$/i;

/** True for a buff icon name (any case) or a number from 0 to 32767, like the game accepts. */
export function isBuff(value: string): boolean {
  const s = value.trim();
  const m = NUMBER.exec(s);

  if (m) {
    const n = parseInt(m[1], m[1].toLowerCase().startsWith('0x') ? 16 : 10);

    return n >= 0 && n <= 0x7fff;
  }

  return LOWER.has(s.toLowerCase());
}
