using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Banc d'essai : enchaîne automatiquement N batailles (rechargement de la scène) et écrit une ligne
/// par bataille au format de l'Annexe B (séparateur tabulation) dans BattleResults/&lt;Label&gt;_annexeB.csv.
/// Une impasse (durée limite dépassée) n'est pas comptabilisée et la bataille est relancée (Annexe B).
/// </summary>
[Serializable]
public class RedBattleSeries
{
	const string HEADER = "INDEX_BATTLE\tIS_VICTORY\tDURATION\tALIVE_DRONES\tALIVE_TURRETS\tREMAINING_CUMULATED_HEALTH_POINTS";

	[Tooltip("Active l'enchaînement automatique des batailles")]
	public bool Enabled = false;
	[Tooltip("Nombre de batailles à jouer dans la série")]
	public int BattleCount = 20;
	[Tooltip("Accélération du temps (au-delà de x3, la physique des grenades est faussée)")]
	[Range(1f, 3f)] public float TimeScale = 1f;
	[Tooltip("Au-delà de cette durée (s), la bataille est considérée comme une impasse et relancée")]
	public float DeadlockTimeout = 300f;
	[Tooltip("Préfixe du fichier de résultats")]
	public string Label = "red";

	// Survivent au rechargement de la scène (pas au rechargement du domaine à l'entrée en Play)
	static int s_BattlesDone;
	static int s_Deadlocks;

	bool m_BattleOver;

	string FilePath => Path.Combine(Application.dataPath, "..", "BattleResults", Label + "_annexeB.csv");

	public void OnBattleStart(MonoBehaviour host)
	{
		m_BattleOver = false;
		if (!Enabled) return;

		Time.timeScale = Mathf.Clamp(TimeScale, 1f, 3f);
		Debug.Log($"[RED série] bataille {s_BattlesDone + 1}/{BattleCount} (impasses relancées : {s_Deadlocks})");
		host.StartCoroutine(DeadlockWatchCoroutine(host));
	}

	/// <summary>À appeler une seule fois en fin de bataille avec la ligne de statistiques (sans index).</summary>
	public void OnBattleEnd(MonoBehaviour host, string statsLine)
	{
		if (m_BattleOver) return;
		m_BattleOver = true;
		if (!Enabled) return;

		int index = AppendResult(statsLine);
		s_BattlesDone++;
		Debug.Log($"[RED série] bataille {index} enregistrée : {statsLine.Replace('\t', ' ')}");

		if (s_BattlesDone < BattleCount) host.StartCoroutine(ReloadCoroutine(2f));
		else
		{
			Debug.Log($"[RED série] terminée : {s_BattlesDone} batailles dans {Path.GetFullPath(FilePath)}");
			Time.timeScale = 1f;
			s_BattlesDone = 0;
		}
	}

	int AppendResult(string statsLine)
	{
		string path = FilePath;
		Directory.CreateDirectory(Path.GetDirectoryName(path));

		int index = 0;
		if (File.Exists(path)) index = Mathf.Max(0, File.ReadAllLines(path).Length - 1);
		else File.WriteAllText(path, HEADER + "\n");

		File.AppendAllText(path, index + "\t" + statsLine + "\n");
		return index;
	}

	IEnumerator DeadlockWatchCoroutine(MonoBehaviour host)
	{
		while (!m_BattleOver)
		{
			if (Timer.Instance && Timer.Value > DeadlockTimeout)
			{
				m_BattleOver = true;
				s_Deadlocks++;
				Debug.LogWarning("[RED série] impasse : bataille non comptabilisée, relance.");
				host.StartCoroutine(ReloadCoroutine(0.5f));
				yield break;
			}
			yield return null;
		}
	}

	static IEnumerator ReloadCoroutine(float realDelay)
	{
		yield return new WaitForSecondsRealtime(realDelay);
		SceneManager.LoadScene(SceneManager.GetActiveScene().name);
	}
}
