using Unity.Netcode;

/// <summary>
/// Atributos já com upgrades, mostrados no quadro de status. Quem calcula é o dono do agente.
/// </summary>
public struct AgentStats : INetworkSerializeByMemcpy, System.IEquatable<AgentStats>
{
    public bool hasWeapon;
    public float damage;
    public float fireRate; // Tiros por segundo
    public float range;
    public float regen;
    public float invulnerability;
    public float speed;

    public bool Equals(AgentStats other) =>
        hasWeapon == other.hasWeapon && damage == other.damage && fireRate == other.fireRate
        && range == other.range && regen == other.regen && invulnerability == other.invulnerability
        && speed == other.speed;
}
