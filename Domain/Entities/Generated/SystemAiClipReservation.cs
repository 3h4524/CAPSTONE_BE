using System;
using System.Collections.Generic;

namespace APCS.Domain.Entities;

public partial class SystemAiClipReservation
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public DateTime ReservedAt { get; set; }

    public string Kind { get; set; } = null!;

    public int Units { get; set; }

    public virtual User User { get; set; } = null!;
}
