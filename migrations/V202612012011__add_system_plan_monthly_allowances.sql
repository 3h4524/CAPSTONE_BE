INSERT INTO public.features
    (code, label, description, group_name, kind, unit, trial_available, is_active, sort_order)
VALUES
    ('monthly_design_images', 'Design images per month', 'Design images generated in a UTC calendar month, including regenerated designs.', 'Design images', 'limit', 'per month', false, true, 26),
    ('monthly_mockups', 'Template mockups per month', 'Template mockups generated in a UTC calendar month.', 'Mockups', 'limit', 'per month', false, true, 42),
    ('monthly_standard_videos', 'Standard videos per month', 'Standard video renders in a UTC calendar month.', 'Video', 'limit', 'per month', false, true, 78)
ON CONFLICT (code) DO NOTHING;

INSERT INTO public.plan_features (plan_id, feature_code, is_enabled, limit_value)
SELECT plan.id, feature.code, true,
    CASE WHEN plan.tier = 'starter-system' THEN feature.starter_limit ELSE feature.pro_limit END
FROM public.subscription_plans plan
CROSS JOIN (VALUES
    ('monthly_design_images', 40, 100),
    ('monthly_mockups', 120, 360),
    ('monthly_standard_videos', 20, 60)
) AS feature(code, starter_limit, pro_limit)
WHERE plan.tier IN ('starter-system', 'pro-system')
ON CONFLICT (plan_id, feature_code) DO NOTHING;
