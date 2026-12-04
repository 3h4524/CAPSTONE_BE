ALTER TABLE public.system_api_key_providers
    DROP CONSTRAINT IF EXISTS system_api_key_providers_provider_check;

ALTER TABLE public.system_api_key_providers
    ADD CONSTRAINT system_api_key_providers_provider_check
    CHECK (provider IN ('ideogram', 'minimax', 'instagram'));

INSERT INTO public.system_api_key_providers (provider, daily_limit_per_key, max_concurrent_per_key, strategy)
VALUES ('instagram', NULL, 3, 'fill')
ON CONFLICT (provider) DO NOTHING;
