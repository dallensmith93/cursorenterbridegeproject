# EnterBridge Case Study - Procurement App

Simple .NET 9 web app for browsing products/prices and managing local orders.

## Run locally

1. Install .NET 9 SDK
2. In this folder run:
   - `dotnet restore`
   - `dotnet run`
3. Open the printed local URL (typically `http://localhost:5xxx`)

## What this build includes

- Product browsing from EnterBridge API (`/api/products`)
- Price lookup and simple 84-day price movement snapshot
- Order creation with:
  - submitting user name
  - product + quantity
  - captured unit price at order time
- Local SQLite persistence in `orders.db`
- Foreman review flow on each order item:
  - approve
  - reject with note
  - adjust quantity
- "Reorder" button to copy a prior order's items into a new draft

## Decisions and interpretation

- **Stack:** .NET minimal API + static HTML/JS for speed and clarity.
- **Data model:** `Orders` + `OrderItems` tables, no auth, store submitter name only.
- **Price movement:** implemented as a practical trend snapshot (first vs latest over last 84 days), enough to support timing conversations without full charting.
- **Foreman workflow:** item-level status updates mimic "review before send" behavior quickly.
- **Frequent orders:** reorder from previous orders to reduce re-entry.

## What I intentionally skipped (time-boxed)

- Full authentication/roles
- Deep analytics dashboards/charts
- Rich responsive design polish
- Automated tests
