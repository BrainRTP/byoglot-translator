import type { ModelInfo } from "../../../lib/opencode/types";
import { pickInitialModels } from "../../../lib/settings/effective";
import { runContract } from "./harness";

type InitialModelsInput = {
  models: ModelInfo[];
  defaultModel: ModelInfo | null;
  connectionId: string;
};

runContract("initial-models", (i: InitialModelsInput) =>
  pickInitialModels(i.models, i.defaultModel, i.connectionId),
);
