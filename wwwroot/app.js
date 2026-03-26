const state = {
  products: [],
  draftItems: []
};

const submittedBy = document.getElementById("submittedBy");
const productsSelect = document.getElementById("productsSelect");
const qtyInput = document.getElementById("qtyInput");
const draftItemsEl = document.getElementById("draftItems");
const draftEmptyEl = document.getElementById("draftEmpty");
const trendText = document.getElementById("trendText");
const ordersEl = document.getElementById("orders");
const ordersEmptyEl = document.getElementById("ordersEmpty");

document.getElementById("loadProductsBtn").addEventListener("click", loadProducts);
document.getElementById("addItemBtn").addEventListener("click", addDraftItem);
document.getElementById("submitOrderBtn").addEventListener("click", submitOrder);
document.getElementById("refreshOrdersBtn").addEventListener("click", loadOrders);
document.getElementById("priceTrendBtn").addEventListener("click", loadPriceTrend);

function statusBadgeClass(status) {
  const s = (status || "").toLowerCase();
  if (s === "approved") return "badge-approved";
  if (s === "rejected") return "badge-rejected";
  return "badge-pending";
}

function setDraftVisibility() {
  const hasItems = state.draftItems.length > 0;
  draftEmptyEl.hidden = hasItems;
  draftItemsEl.hidden = !hasItems;
}

async function loadProducts() {
  const data = await fetchJson("/api/products?sortBy=Name&pageSize=200");
  state.products = data.items || data || [];
  productsSelect.innerHTML = state.products
    .map(p => `<option value="${p.id}">${escapeHtml(p.name)}</option>`)
    .join("");
}

function escapeHtml(s) {
  return String(s)
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;");
}

function addDraftItem() {
  const productId = Number(productsSelect.value);
  const product = state.products.find(p => p.id === productId);
  if (!product) return;
  const qty = Number(qtyInput.value || "1");
  state.draftItems.push({
    productId: product.id,
    productName: product.name,
    quantity: qty,
    unitPriceAtOrder: Number(product.currentPrice ?? product.price ?? 0)
  });
  renderDraft();
}

function renderDraft() {
  setDraftVisibility();
  draftItemsEl.innerHTML = state.draftItems
    .map(
      (i, idx) => `
    <li class="draft-item">
      <div class="draft-item-main">
        <div class="draft-item-name">${escapeHtml(i.productName)}</div>
        <div class="draft-item-meta">Qty ${i.quantity} · $${i.unitPriceAtOrder.toFixed(2)} each</div>
      </div>
      <button type="button" class="btn btn-danger btn-sm" onclick="removeDraft(${idx})">Remove</button>
    </li>`
    )
    .join("");
}

window.removeDraft = function removeDraft(idx) {
  state.draftItems.splice(idx, 1);
  renderDraft();
};

async function submitOrder() {
  if (!submittedBy.value.trim() || state.draftItems.length === 0) {
    alert("Name and at least one item required.");
    return;
  }
  await fetchJson("/api/orders", {
    method: "POST",
    body: JSON.stringify({
      submittedBy: submittedBy.value.trim(),
      items: state.draftItems
    })
  });
  state.draftItems = [];
  renderDraft();
  await loadOrders();
}

async function loadPriceTrend() {
  const productId = Number(productsSelect.value);
  const result = await fetchJson(`/api/price-movement/${productId}`);
  if (result.message) {
    trendText.textContent = result.message;
    return;
  }
  const dir = result.movementPercent > 0 ? "up" : result.movementPercent < 0 ? "down" : "flat";
  trendText.textContent = `Last 84 days (${dir}): $${result.firstPrice.toFixed(2)} → $${result.latestPrice.toFixed(2)} (${result.movementPercent > 0 ? "+" : ""}${result.movementPercent}%).`;
}

async function loadOrders() {
  const orders = await fetchJson("/api/orders");
  ordersEmptyEl.hidden = orders.length > 0;
  ordersEl.innerHTML = orders.map(o => renderOrder(o)).join("");
}

function renderOrder(order) {
  const items = order.items || [];
  const itemsHtml = items
    .map(
      item => `
    <li class="order-line">
      <div class="order-line-top">
        <span class="order-line-name">${escapeHtml(item.productName)}</span>
        <span class="badge ${statusBadgeClass(item.status)}">${escapeHtml(item.status)}</span>
      </div>
      <div class="order-line-detail">Qty ${item.quantity} · $${item.unitPriceAtOrder.toFixed(2)} each</div>
      <div class="order-actions">
        <button type="button" class="btn btn-secondary btn-sm" onclick="approveItem(${item.id})">Approve</button>
        <button type="button" class="btn btn-danger btn-sm" onclick="rejectItem(${item.id})">Reject</button>
        <button type="button" class="btn btn-ghost btn-sm" onclick="editQty(${item.id}, ${item.quantity})">Edit qty</button>
      </div>
    </li>`
    )
    .join("");

  return `
    <article class="order-card">
      <div class="order-card-head">
        <div>
          <div class="order-title">Order #${order.id}</div>
          <div class="order-meta">${escapeHtml(order.submittedBy)} · ${new Date(order.createdUtc).toLocaleString()}</div>
        </div>
        <button type="button" class="btn btn-ghost btn-sm" onclick="reorder(${order.id})">Reorder</button>
      </div>
      <ul class="order-items">${itemsHtml}</ul>
    </article>`;
}

window.approveItem = async function approveItem(itemId) {
  await review(itemId, "Approved");
};

window.rejectItem = async function rejectItem(itemId) {
  const note = prompt("Reason for rejection?");
  await review(itemId, "Rejected", null, note || "");
};

window.editQty = async function editQty(itemId, currentQty) {
  const value = prompt("New quantity", String(currentQty));
  if (!value) return;
  await review(itemId, "Pending", Number(value));
};

window.reorder = async function reorder(orderId) {
  const orders = await fetchJson("/api/orders");
  const order = orders.find(o => o.id === orderId);
  if (!order) return;
  state.draftItems = order.items.map(i => ({
    productId: i.productId,
    productName: i.productName,
    quantity: i.quantity,
    unitPriceAtOrder: i.unitPriceAtOrder
  }));
  renderDraft();
  window.scrollTo({ top: 0, behavior: "smooth" });
};

async function review(itemId, status, quantity, foremanNote) {
  await fetchJson(`/api/order-items/${itemId}/review`, {
    method: "PUT",
    body: JSON.stringify({ status, quantity, foremanNote })
  });
  await loadOrders();
}

async function fetchJson(url, options = {}) {
  const res = await fetch(url, {
    headers: { "Content-Type": "application/json" },
    ...options
  });
  if (!res.ok) {
    throw new Error(`Request failed: ${res.status}`);
  }
  return await res.json();
}

setDraftVisibility();
loadProducts();
loadOrders();
