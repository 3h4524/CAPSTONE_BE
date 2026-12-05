ALTER TABLE public.instagram_integrations
  ADD COLUMN IF NOT EXISTS page_id varchar(255),
  ADD COLUMN IF NOT EXISTS granted_permissions text,
  ADD COLUMN IF NOT EXISTS status varchar(30) NOT NULL DEFAULT 'Active';

ALTER TABLE public.instagram_integrations
  DROP CONSTRAINT IF EXISTS instagram_integrations_status_check;

ALTER TABLE public.instagram_integrations
  ADD CONSTRAINT instagram_integrations_status_check
  CHECK (status IN ('Active', 'NeedsReconnect'));

DROP INDEX IF EXISTS public.ux_instagram_integrations_account_id;

CREATE UNIQUE INDEX IF NOT EXISTS ux_instagram_integrations_user_account
  ON public.instagram_integrations (owner_user_id, instagram_account_id)
  WHERE deleted_at IS NULL;
