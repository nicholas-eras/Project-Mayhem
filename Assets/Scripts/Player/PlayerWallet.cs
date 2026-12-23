// PlayerWallet.cs
using UnityEngine;
using UnityEngine.Events;

public class PlayerWallet : MonoBehaviour
{
    // Dinheiro é INDIVIDUAL, não precisa de WalletManager para isso.
    private int currentMoney = 0; 
    public int CurrentMoney => currentMoney; 
    
    // Evento NÃO-ESTÁTICO para a UI do Owner se inscrever
    public UnityAction<int> OnMoneyChanged; 

    /// <summary>Tudo que já foi gasto nesta partida; o LanSync usa para conciliar o saldo.</summary>
    public int TotalSpent { get; private set; }

    void Awake()
    {
        currentMoney = 0;
    }

    /// <summary>
    /// Adiciona dinheiro. Chamado pela Coin.
    /// </summary>
    public void AddMoney(int amount)
    {
        if (amount <= 0) return;
        currentMoney += amount;
        MatchStats.Earned(this, amount);
        OnMoneyChanged?.Invoke(currentMoney);
    }
    
    /// <summary>
    /// Gasta dinheiro. Chamado pelo UpgradeManager.
    /// </summary>
    public bool SpendMoney(int amount)
    {
        if (amount <= 0) return false;

        if (currentMoney >= amount)
        {
            currentMoney -= amount;
            TotalSpent += amount;
            OnMoneyChanged?.Invoke(currentMoney);
            return true;
        }
        return false;
    }

    /// <summary>(Cliente) Saldo ditado pelo Host.</summary>
    public void SyncMoney(int amount)
    {
        amount = Mathf.Max(0, amount);
        if (amount == currentMoney) return;
        currentMoney = amount;
        OnMoneyChanged?.Invoke(currentMoney);
    }

    /// <summary>(Host) Aplica as compras feitas na loja de um cliente.</summary>
    public void ApplyRemoteSpend(int totalSpent)
    {
        int spent = totalSpent - TotalSpent;
        if (spent <= 0) return;
        TotalSpent = totalSpent;
        SyncMoney(currentMoney - spent);
    }
}