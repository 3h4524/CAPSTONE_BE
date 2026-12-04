ALTER TABLE public.system_ai_clip_reservations
    ADD COLUMN kind text NOT NULL DEFAULT 'clip',
    ADD CONSTRAINT chk_system_ai_reservation_kind CHECK (kind IN ('clip', 'keyframe'));

CREATE INDEX idx_system_ai_reservations_user_kind_reserved
    ON public.system_ai_clip_reservations (user_id, kind, reserved_at);
