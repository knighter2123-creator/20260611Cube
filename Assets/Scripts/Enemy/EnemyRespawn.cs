using System.Collections;
using UnityEngine;


public class EnemyRespawn : MonoBehaviour
{
    public static EnemyRespawn Instance { get; private set; }

    [Header("이 프리팹이 따라갈 이동 경로")]
    [SerializeField] private Transform[] spawnWaypoints;

    [Header("월드별 적 세트")]
    [SerializeField] private WorldEnemySet[] worldSets;

    [Tooltip("적 생성 주기")]
    [SerializeField] private float respawnDelay = 3f;

    [Tooltip("증강 등으로 주기가 줄어들 때의 하한선(초)")]
    [SerializeField] private float minRespawnDelay = 0.15f;

    [Header("다수 생성")]
    [Tooltip("한 번의 생성 주기")]
    [SerializeField] private int enemiesPerSpawn = 1;

    [Tooltip("흩뿌려 배치할 반지름(월드 단위)")]
    [SerializeField] private float spawnJitterRadius = 0.3f;

    [Header("풀 예열 개수")]
    [SerializeField] private int prewarmCount = 12;

    private bool  bossSpawned    = false;
    private float statMultiplier = 1f;

   
    private GameObject currentEnemyPrefab;
    private GameObject currentBossPrefab;
    private float      currentSpeedMult = 1f;
    private float      currentDelay;

    private HpBar     hpBarRoot;          // 매 스폰마다 씬을 뒤지지 않도록 캐싱
    private Coroutine respawnCoroutine;

    private int  SpawnCount => Mathf.Max(1, enemiesPerSpawn);
    private bool HasWaypoints => spawnWaypoints != null && spawnWaypoints.Length > 0;

    void Awake()
    {
        
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        currentDelay = respawnDelay;   
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Start()
    {
        hpBarRoot = FindFirstObjectByType<HpBar>();

    }
    public void ResetStage(float newStatMult, int world, int stage)
    {
        statMultiplier = newStatMult;
        bossSpawned    = false;

        ApplyStageSet(world, stage);

        
        if (respawnCoroutine != null) StopCoroutine(respawnCoroutine);
        respawnCoroutine = StartCoroutine(RespawnLoop());

        GameLog.Info($" {world}-{stage} 시작 — 프리팹: {currentEnemyPrefab?.name} " +
                  $"/ 스탯 x{statMultiplier:F3} / 속도 x{currentSpeedMult:F2} / 주기 {currentDelay:F2}s " +
                  $"/ 동시 생성 {SpawnCount}마리");
    }

    
    private void ApplyStageSet(int world, int stage)
    {
        if (worldSets == null || worldSets.Length == 0)
        {
            Debug.LogError("[EnemyRespawn] worldSets가 비어 있습니다. 인스펙터에서 WorldEnemySet 에셋을 넣어주세요.");
            return;
        }

      
        int idx = Mathf.Clamp(world - 1, 0, worldSets.Length - 1);
        var set = worldSets[idx];

        if (set == null)
        {
            Debug.LogError($"[EnemyRespawn] worldSets[{idx}] 가 비어 있습니다(None).");
            return;
        }

      
        currentEnemyPrefab = set.normalPrefab;
        currentBossPrefab  = set.bossPrefab;
        currentSpeedMult   = 1f;
        currentDelay       = respawnDelay;

      
        var ov = set.GetOverride(stage);
        if (ov != null)
        {
            if (ov.prefab != null) currentEnemyPrefab = ov.prefab;   // 비어 있으면 기본 프리팹 유지
            currentSpeedMult = ov.speedMultiplier;
            currentDelay     = respawnDelay * ov.respawnDelayMultiplier;
        }

        // 매 스테이지 예열(부족분만, 여러 프레임에 나눠) — 보스도 1마리 미리 만들어 등장 순간 멈칫 방지
        ObjectPoolManager pool = ObjectPoolManager.Instance;
        if (pool != null)
        {
            pool.PrewarmOverFrames(currentEnemyPrefab, prewarmCount);
            pool.PrewarmOverFrames(currentBossPrefab, 1);
        }
    }

    void SpawnEnemy()
    {
        if (bossSpawned || currentEnemyPrefab == null) return;

        int count = SpawnCount;
        for (int i = 0; i < count; i++)
            Spawn(currentEnemyPrefab, GetSpawnOffset(i, count));
    }

    public void SpawnBoss()
    {
        if (bossSpawned || currentBossPrefab == null) return;
        bossSpawned = true;

        // 보스는 항상 정확히 waypoint 위치에서 등장 (오프셋 없음)
        Spawn(currentBossPrefab, Vector2.zero);
        HapticManager.PlayHeavy();   // 보스 등장 진동 
        GameLog.Info("보스 소환!");
    }

    /// <summary>동시 스폰 count 마리 중 index 번째 오프셋(1마리면 0) — 랜덤은 겹칠 수 있어 원 위 등각 배치로 겹침 없음 보장.</summary>
    private Vector2 GetSpawnOffset(int index, int count)
    {
        if (count <= 1 || spawnJitterRadius <= 0f) return Vector2.zero;

        float angle = (360f / count) * index * Mathf.Deg2Rad;
        return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * spawnJitterRadius;
    }

  
    private GameObject Spawn(GameObject prefab, Vector2 offset)
    {
        if (ObjectPoolManager.Instance == null || !HasWaypoints) return null;

        Vector3 spawnPos = spawnWaypoints[0].position + (Vector3)offset;
        GameObject obj = ObjectPoolManager.Instance.GetInactive(prefab, spawnPos, Quaternion.identity);
        if (obj == null) return null;

        // ② 스탯·디버프 초기화 (SetActive 이전이어야 함)
        if (obj.TryGetComponent(out Enemy enemy))
            enemy.OnSpawnFromPool(statMultiplier);

        // ③④ 속도 배율 → 오프셋 → 경로 세팅 (반드시 ②보다 뒤)
        if (obj.TryGetComponent(out TargetMove move))
        {
            move.SetSpawnSpeedMultiplier(currentSpeedMult);
            move.SetPathOffset(offset);
            move.SetupPath(spawnWaypoints);
        }

        // ⑤ 이제 켠다
        obj.SetActive(true);

        // ⑥ HpBar는 활성화 이후 등록
        hpBarRoot?.RegisterEnemy(obj);
        return obj;
    }

    /// <summary>스폰 루프 — 증강이 도중에 주기를 바꾸므로 매 주기 delay 재계산, WaitForSeconds 는 값이 바뀔 때만 새로 생성(할당 절약).</summary>
    private IEnumerator RespawnLoop()
    {
        float lastDelay = -1f;
        WaitForSeconds wait = null;

        while (true)
        {
            float delay = Mathf.Max(minRespawnDelay, currentDelay * AugmentManager.SpawnDelay);

            // float는 미세한 오차가 생기므로 == 대신 Approximately로 비교합니다.
            if (!Mathf.Approximately(delay, lastDelay))
            {
                lastDelay = delay;
                wait = new WaitForSeconds(delay);
            }

            yield return wait;
            SpawnEnemy();
        }
    }
}
