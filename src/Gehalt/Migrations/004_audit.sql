-- What changes something important (ARCHITECTURE 9). The detail names the subject and plain facts: never a secret, never an amount.
create table app_audit (
  id uuid primary key, user_id uuid references users (id) on delete set null,
  at timestamptz not null, action text not null, subject uuid, detail jsonb not null default '{}'
);
create index app_audit_user_idx on app_audit (user_id, at desc);
