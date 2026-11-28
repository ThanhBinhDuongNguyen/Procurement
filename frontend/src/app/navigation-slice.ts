import { createSlice } from "@reduxjs/toolkit";

const navigation = createSlice({
  name: "navigation",
  initialState: { expanded: true, purchaseOpen: true, operationsOpen: true },
  reducers: {
    toggleSidebar(state) { state.expanded = !state.expanded; },
    togglePurchase(state) { if (!state.expanded) { state.expanded = true; state.purchaseOpen = true; } else state.purchaseOpen = !state.purchaseOpen; },
    toggleOperations(state) { if (!state.expanded) { state.expanded = true; state.operationsOpen = true; } else state.operationsOpen = !state.operationsOpen; },
  },
});
export const { toggleSidebar, togglePurchase, toggleOperations } = navigation.actions;
export default navigation.reducer;
