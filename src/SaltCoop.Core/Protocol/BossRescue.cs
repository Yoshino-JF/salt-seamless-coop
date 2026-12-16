namespace SaltCoop.Core.Protocol
{
    // A spectator announces readiness (no caster, ticket zero). The host issues one ticket for
    // that death. A living caster requests that ticket and only the host confirms it to the team.
    public readonly struct BossRescue : IMessage
    {
        public readonly byte Target, Caster;
        public readonly uint Ticket;
        public BossRescue(byte target, byte caster, uint ticket)
        {
            Target = target;
            Caster = caster;
            Ticket = ticket;
        }

        public bool Waiting => Caster == MonsterState.NoPlayer;
        public bool Valid => Target < 4 && (Waiting || (Caster < 4 && Caster != Target && Ticket != 0));
        public bool FromGuest(byte id) => Valid && (Waiting ? Target == id && Ticket == 0 : Caster == id);
    }
}
