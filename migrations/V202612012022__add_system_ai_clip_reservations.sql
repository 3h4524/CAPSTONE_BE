CREATE TABLE public.system_ai_clip_reservations (
    id uuid PRIMARY KEY,
    user_id uuid NOT NULL REFERENCES public.users(id) ON DELETE CASCADE,
    reserved_at timestamptz NOT NULL
);

CREATE INDEX idx_system_ai_clip_reservations_user_reserved
    ON public.system_ai_clip_reservations (user_id, reserved_at);
