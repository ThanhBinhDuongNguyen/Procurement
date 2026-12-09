import { createSlice, type PayloadAction } from "@reduxjs/toolkit";

const procurementScope = createSlice({
  name: "procurementScope",
  initialState: { legalEntityId: null as string | null },
  reducers: {
    activateProcurementScope(state, action: PayloadAction<string>) {
      state.legalEntityId = action.payload;
    },
  },
});

export const { activateProcurementScope } = procurementScope.actions;
export default procurementScope.reducer;
