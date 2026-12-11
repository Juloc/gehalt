-- Milestone 1: a person's profile, salary history and other income (ARCHITECTURE 2.1). Every row names its person (DATA-03) and goes with the person (AUTH-12).

-- the engine's input as JSON, read and written whole; pay_day is the usual day of the salary payment (for the expected salary)
create table profiles (
  user_id     uuid primary key references users (id) on delete cascade,
  payload     jsonb not null,
  pay_day     smallint check (pay_day between 1 and 31),
  updated_at  timestamptz not null default now()
);

-- a dated change of the profile as a merge patch; the profile in force on a date is the chain of patches up to it, in the order (effective_date, sort_order)
create table history_events (
  id              uuid primary key,
  user_id         uuid not null references users (id) on delete cascade,
  effective_date  date not null,
  sort_order      int not null default 1,
  event_type      text not null check (event_type in ('salary', 'tax', 'marriage', 'child', 'family', 'worktime', 'benefit', 'company-car', 'pension', 'insurance', 'job', 'other', 'combined')),
  title           text not null,
  note            text,
  patch           jsonb not null,
  created_at      timestamptz not null default now(),
  updated_at      timestamptz not null default now()
);
create index history_events_user_idx on history_events (user_id, effective_date, sort_order);

-- regular income that is neither salary nor an employer benefit; it never enters the salary calculation
create table other_income (
  id                           uuid primary key,
  user_id                      uuid not null references users (id) on delete cascade,
  income_type                  text not null,
  label                        text,
  monthly_amount               numeric(14, 2) not null check (monthly_amount >= 0),
  valid_from                   date not null,
  valid_to                     date,
  counts_toward_personal_income boolean not null default false,
  note                         text,
  created_at                   timestamptz not null default now(),
  updated_at                   timestamptz not null default now(),
  check (valid_to is null or valid_to >= valid_from)
);
create index other_income_user_idx on other_income (user_id, valid_from);
