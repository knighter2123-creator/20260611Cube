using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;


public partial class Enemy : MonoBehaviour, ITakeDamage
{
    
    public static readonly List<Enemy> Active = new List<Enemy>(64);

    [Header("Enemy 스탯")]
    [SerializeField] protected float currentHealth;
    [SerializeField] protected float maxHealth = 100f;
    [SerializeField] protected float defence   = 5f;

    [SerializeField] protected int rewardGold = 10;
    [SerializeField] protected int rewardExp  = 5;

    [Header("사망 연출")]
    [Tooltip("사망 애니메이션(EnemyDeathAnimator)을 재생한 뒤 사라집니다. 끄면 즉시 사라집니다")]
    [SerializeField] private bool useDeathEffect = true;

    protected float statMult = 1f;   // 스폰 시 받은 누적 배율 (체력·골드용)
    protected double expMult = 1.0;  // 스폰 시 스테이지 기준 경험치 배율 (체력 배율과 분리)

  
    protected float baseMaxHealth;
    protected float baseDefence;

    public bool isDead { get; set; }

    private GameObject   hpBarObject;
    private EnemyHpBar   hpBarController;
    private Collider2D[] cachedColliders;

    private EnemyDeathAnimator deathAnimator;
    private bool returnedToPool;   

    
    private static readonly ProfilerMarker DieMarker     = new ProfilerMarker("Enemy.Die");
    private static readonly ProfilerMarker CleanupMarker = new ProfilerMarker("Enemy.Die.Cleanup");
    private static readonly ProfilerMarker RewardMarker  = new ProfilerMarker("Enemy.Die.Rewards");
    private static readonly ProfilerMarker ReportMarker  = new ProfilerMarker("Enemy.Die.ReportKill");
    private static readonly ProfilerMarker EffectMarker  = new ProfilerMarker("Enemy.Die.Effect");

    void Awake()
    {
        baseMaxHealth   = maxHealth;
        baseDefence     = defence;
        cachedColliders = GetComponentsInChildren<Collider2D>(true);

        CacheDebuffRefs(); 

        if (useDeathEffect)
            deathAnimator = EnemyDeathAnimator.GetOrAdd(gameObject);
    }

    void OnEnable()  => Active.Add(this);
    void OnDisable() => Active.Remove(this);

    public void SetHpBar(GameObject hpBar)
    {
        hpBarObject     = hpBar;
        hpBarController = hpBar.GetComponentInChildren<EnemyHpBar>();
        RefreshHpBar();
    }

    
    public void OnSpawnFromPool(float mult)
    {
        isDead          = false;
        returnedToPool  = false;
        hpBarObject     = null;
        hpBarController = null;

        SetCollidersEnabled(true);

        deathAnimator?.ResetState();
        ResetDebuffs();
        ApplyStatMultiplier(mult);
        expMult = StageFormula.CurrentExpMult();

        OnResetForSpawn();
    }

   
    protected virtual void OnResetForSpawn() { }

   
    public virtual void ApplyStatMultiplier(float mult)
    {
        statMult      = mult;
        maxHealth     = baseMaxHealth * mult;
        defence       = baseDefence;      
        currentHealth = maxHealth;
        RefreshHpBar();
    }

    // 일반 데미지 (스킬용 — 크리티컬 없음)
    public virtual void TakeDamage(float damage)
    {
        TakeDamage(damage, isCritical: false);
    }

    public virtual void TakeDamage(float damage, bool isCritical)
    {
        if (isDead) return;

     
        float effectiveDefence = defence * _armorBreakMultiplier * AugmentManager.EnemyDefense;
        float finalDamage      = Mathf.Max(damage - effectiveDefence, 0f);

        currentHealth = Mathf.Max(currentHealth - finalDamage, 0f);
        RefreshHpBar();

      
        DamageTextPool damageText = DamageTextPool.Instance;
        if (damageText != null)
        {
            int shown = Mathf.RoundToInt(finalDamage);
            if (_dotTick) damageText.ShowDoT(transform.position, shown);   
            else          damageText.ShowDamage(transform.position, shown, isCritical);
        }

        if (currentHealth <= 0)
            Die();
    }

  
    protected void Die()
    {
        if (isDead) return;
        isDead = true;

        using (DieMarker.Auto())
        {
            using (CleanupMarker.Auto())
            {
                // 사망 연출 동안 아직 살아있는 것처럼 취급되지 않도록 즉시 목록에서 제외.
                Active.Remove(this);

                // 늦게 들어오는 총알 충돌로 중복 처리되는 것 방지
                SetCollidersEnabled(false);

               
                GrayscaleEffect.Clear(gameObject);

                StopAllDebuffs();
                RemoveHpBar();
            }

            using (RewardMarker.Auto()) GrantRewards();
            using (ReportMarker.Auto()) ReportKill();

            // 연출이 끝난 뒤 풀로 반환
            using (EffectMarker.Auto())
            {
                if (useDeathEffect && deathAnimator != null && gameObject.activeInHierarchy)
                    deathAnimator.Play(ReturnToPool);
                else
                    ReturnToPool();
            }
        }
    }

   
    protected virtual void GrantRewards()
    {
        CurrencyManager.Instance?.AddGold(Mathf.RoundToInt(rewardGold * statMult));
        LevelUpManager.Instance?.AddExp((long)Math.Round(rewardExp * expMult));
    }

    
    protected virtual void ReportKill()
    {
        StageManager.Instance?.ReportEnemyKill();
        MissionManager.Instance?.ReportEnemyKill();
    }
    protected void ReturnToPool()
    {
        if (returnedToPool) return;  
        returnedToPool = true;

        if (ObjectPoolManager.Instance != null)
            ObjectPoolManager.Instance.Return(gameObject);
        else
            gameObject.SetActive(false);
    }

    public void RemoveHpBar()
    {
        if (hpBarObject != null)
        {
            // HP 바는 HpBar 루트가 풀링
            HpBar root = hpBarObject.GetComponentInParent<HpBar>(true);
            if (root != null) root.Release(hpBarObject);
            else              Destroy(hpBarObject);
        }

        hpBarObject     = null;
        hpBarController = null;
    }


    private void RefreshHpBar()
    {
        if (hpBarController != null) hpBarController.UpdateHp(currentHealth, maxHealth);
    }

    private void SetCollidersEnabled(bool enabled)
    {
        for (int i = 0; i < cachedColliders.Length; i++)
            cachedColliders[i].enabled = enabled;
    }
}
