import { configureStore } from "@reduxjs/toolkit";
import requestDraftReducer from "@/features/procurement/store/request-draft-slice";
import navigationReducer from "./navigation-slice";
import procurementScopeReducer from "./procurement-scope-slice";

export const store = configureStore({ reducer: { requestDraft: requestDraftReducer, navigation: navigationReducer, procurementScope: procurementScopeReducer } });

export type RootState = ReturnType<typeof store.getState>;
export type AppDispatch = typeof store.dispatch;
