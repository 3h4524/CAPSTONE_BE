INSERT INTO public.features
    (code, label, description, group_name, kind, trial_available, is_active, sort_order)
VALUES
    ('system_lite_ai_clips', 'Included MiniMax H3 Lite clips',
     'Use the platform''s MiniMax H3 Lite model, with up to six seconds per AI clip.',
     'Video', 'flag', false, true, 82)
ON CONFLICT (code) DO NOTHING;

INSERT INTO public.plan_features (plan_id, feature_code, is_enabled, limit_value)
SELECT id, 'system_lite_ai_clips', true, NULL
FROM public.subscription_plans
WHERE tier = 'pro-system'
ON CONFLICT (plan_id, feature_code) DO NOTHING;
