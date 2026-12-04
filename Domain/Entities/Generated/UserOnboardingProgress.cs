using System;
using System.Collections.Generic;

namespace APCS.Domain.Entities;

public partial class UserOnboardingProgress
{
    public Guid UserId { get; set; }

    public string GuideProgress { get; set; } = null!;

    public bool ChecklistDismissed { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual User User { get; set; } = null!;
}
