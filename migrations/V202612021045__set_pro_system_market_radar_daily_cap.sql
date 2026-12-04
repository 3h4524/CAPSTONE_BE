-- Bound full Market Radar AI analyses on the new Pro system-key tier to 20 per UTC day.
-- Upsert so an existing row is corrected as well as a missing row being added.
INSERT INTO public.plan_features (plan_id, feature_code, is_enabled, limit_value)
SELECT plan.id, 'daily_opportunity_analysis_cap', true, 20
FROM public.subscription_plans AS plan
WHERE plan.tier = 'pro-system'
ON CONFLICT (plan_id, feature_code) DO UPDATE
SET is_enabled = EXCLUDED.is_enabled,
    limit_value = EXCLUDED.limit_value;
