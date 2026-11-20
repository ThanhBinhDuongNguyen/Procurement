import { configureStore } from "@reduxjs/toolkit";
import requestDraftReducer from "@/features/procurement/store/request-draft-slice";

export const store = configureStore({ reducer: { requestDraft: requestDraftReducer } });

export type RootState = ReturnType<typeof store.getState>;
export type AppDispatch = typeof store.dispatch;
