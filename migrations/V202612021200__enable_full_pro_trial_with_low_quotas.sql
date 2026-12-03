-- The free trial receives every currently active catalog feature that its selected Pro plan has.
-- Backend trial allowances remain the actual usage guardrails for expensive operations.
UPDATE public.features
SET trial_available = true,
    updated_at = now()
WHERE is_active = true AND trial_available = false;

-- If the old Pro tier is no longer sold, move the default trial to the current Pro-System plan.
UPDATE public.plan_settings AS settings
SET value = 'pro-system', updated_at = now()
WHERE settings.key = 'trial_plan_tier'
  AND settings.value = 'pro'
  AND EXISTS (SELECT 1 FROM public.subscription_plans p WHERE p.tier = 'pro-system' AND p.is_active = true)
  AND NOT EXISTS (SELECT 1 FROM public.subscription_plans p WHERE p.tier = 'pro' AND p.is_active = true);

-- Conservative whole-trial allowances for the additional Pro AI features.
-- ON CONFLICT DO NOTHING preserves any values an Admin has already configured.
INSERT INTO public.usage_allowances (scope, code, limit_value, updated_at, updated_by)
VALUES
    ('trial', 'lifestyle_mockups', 5, NULL, NULL),
    ('trial', 'ai_clips', 1, NULL, NULL),
    ('trial', 'studio_keyframes', 1, NULL, NULL),
    ('trial', 'seo_evaluations', 5, NULL, NULL),
    ('trial', 'opportunity_analyses', 5, NULL, NULL),
    ('trial', 'opportunity_analyses_per_day', 2, NULL, NULL)
ON CONFLICT (scope, code) DO NOTHING;
