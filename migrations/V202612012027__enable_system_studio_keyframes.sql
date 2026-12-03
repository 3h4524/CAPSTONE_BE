INSERT INTO public.features
    (code, label, description, group_name, kind, trial_available, is_active, sort_order)
VALUES
    ('system_studio_keyframes', 'Included studio keyframes',
     'Generate studio keyframes with the platform''s Gemini key.', 'Video', 'flag', false, true, 84)
ON CONFLICT (code) DO NOTHING;

INSERT INTO public.plan_features (plan_id, feature_code, is_enabled, limit_value)
SELECT id, 'system_studio_keyframes', true, NULL
FROM public.subscription_plans
WHERE tier = 'pro-system'
ON CONFLICT (plan_id, feature_code) DO NOTHING;
