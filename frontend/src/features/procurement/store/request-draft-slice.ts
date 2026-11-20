import { createSlice, type PayloadAction } from "@reduxjs/toolkit";
import type { LineItem } from "../types/line-item";

type DraftState = {
  lineItems: LineItem[];
  status: "Nháp" | "Chờ duyệt";
};

const initialState: DraftState = { lineItems: [], status: "Nháp" };

const requestDraftSlice = createSlice({
  name: "requestDraft",
  initialState,
  reducers: {
    addLineItem(state, action: PayloadAction<LineItem>) {
      state.lineItems.push(action.payload);
    },
    updateLineItem(state, action: PayloadAction<LineItem>) {
      const index = state.lineItems.findIndex((item) => item.id === action.payload.id);
      if (index >= 0) state.lineItems[index] = action.payload;
    },
    removeLineItem(state, action: PayloadAction<string>) {
      state.lineItems = state.lineItems.filter((item) => item.id !== action.payload);
    },
    setRequestStatus(state, action: PayloadAction<DraftState["status"]>) {
      state.status = action.payload;
    },
  },
});

export const { addLineItem, removeLineItem, setRequestStatus, updateLineItem } = requestDraftSlice.actions;
export default requestDraftSlice.reducer;
