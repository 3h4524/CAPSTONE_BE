-- Stage data-driven system-only flag and daily/monthly limits for all remaining system-plan operations
-- so no quota values or tier names need to be hardcoded in application services.
INSERT INTO public.features
    (code, label, description, group_name, kind, unit, trial_available, is_active, sort_order)
VALUES
    ('system_keys_only', 'Platform keys only',
     'Run all AI features exclusively on APCS platform keys without using Seller-owned API keys.',
     'Workflow', 'flag', NULL, false, true, 15),
    ('daily_lifestyle_cap', 'Daily lifestyle mockup cap',
     'Most AI lifestyle edits made per UTC day on a system-key plan.',
     'Safety caps', 'limit', 'per day', false, true, 54),
    ('monthly_lifestyle_mockups', 'Lifestyle mockups per month',
     'AI lifestyle edits generated in a UTC calendar month.',
     'Mockups', 'limit', 'per month', false, true, 55),
    ('daily_seo_cap', 'Daily SEO evaluation cap',
     'Most listing SEO evaluations scored per UTC day on a system-key plan.',
     'Safety caps', 'limit', 'per day', false, true, 64),
    ('monthly_seo_evaluations', 'SEO evaluations per month',
     'Listing SEO evaluations scored in a UTC calendar month.',
     'Listing', 'limit', 'per month', false, true, 65),
    ('daily_ai_clip_cap', 'Daily AI clip cap',
     'Most AI video clips generated per UTC day on a system-key plan.',
     'Safety caps', 'limit', 'per day', false, true, 85),
    ('monthly_ai_clips', 'AI clips per month',
     'AI video clips generated in a UTC calendar month.',
     'Video', 'limit', 'per month', false, true, 86),
    ('daily_studio_keyframe_cap', 'Daily studio keyframe cap',
     'Most AI studio keyframes generated per UTC day on a system-key plan.',
     'Safety caps', 'limit', 'per day', false, true, 87),
    ('monthly_studio_keyframes', 'Studio keyframes per month',
     'AI studio keyframes generated in a UTC calendar month.',
     'Video', 'limit', 'per month', false, true, 88),
    ('daily_zip_cap', 'Daily ZIP export cap',
     'Most ZIP export packages built per UTC day on a system-key plan.',
     'Safety caps', 'limit', 'per day', false, true, 96),
    ('monthly_zip_exports', 'ZIP exports per month',
     'ZIP export packages built in a UTC calendar month.',
     'Workflow', 'limit', 'per month', false, true, 97)
ON CONFLICT (code) DO NOTHING;

INSERT INTO public.plan_features (plan_id, feature_code, is_enabled, limit_value)
SELECT plan.id, feature.code, true,
    CASE WHEN plan.tier = 'starter-system' THEN feature.starter_limit ELSE feature.pro_limit END
FROM public.subscription_plans plan
CROSS JOIN (VALUES
    ('system_keys_only', NULL::integer, NULL::integer, false),
    ('daily_zip_cap', 3, 6, false),
    ('monthly_zip_exports', 12, 36, false),
    ('daily_lifestyle_cap', NULL, 2, true),
    ('monthly_lifestyle_mockups', NULL, 10, true),
    ('daily_seo_cap', NULL, 2, true),
    ('monthly_seo_evaluations', NULL, 10, true),
    ('daily_ai_clip_cap', NULL, 1, true),
    ('monthly_ai_clips', NULL, 4, true),
    ('daily_studio_keyframe_cap', NULL, 1, true),
    ('monthly_studio_keyframes', NULL, 4, true)
) AS feature(code, starter_limit, pro_limit, pro_only)
WHERE plan.tier IN ('starter-system', 'pro-system')
  AND (NOT feature.pro_only OR plan.tier = 'pro-system')
ON CONFLICT (plan_id, feature_code) DO NOTHING;
