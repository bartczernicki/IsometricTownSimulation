# Starting Maplewood

The menu uses a [close-up of Main Street](../wwwroot/main-street.webp) captured from the simulation. The setup banner crops the same image. The town clock, renderer, simulation workers and autosave start only after you choose a town.

## Starting a town

| Choice | What happens |
| --- | --- |
| **Start New Simulation** | Always start fresh at 6 AM with windy weather, 240 neighbors, 60 vehicles and seed 1946. Existing towns keep their own saves. |
| **Continue Simulation** | Opens the town list even if there's only one save. Choose **Resume** beside your town. This option is disabled when the list is empty. |
| **Configure Simulation** | Adjust the seed, population, traffic and starting distributions. Choose **Start New Simulation** here to start a fresh town with those settings. |

**Simulation Seed** accepts integers from 1 to 1,000,000. A seed determines the starting population. Several towns can share that population and develop different histories. The story stays on Saturday, August 17, 1946. Choose **Random** for a different seed or enter a previous seed with the same settings to recreate the starting population.

Returning to the menu keeps your draft for this visit. To use it, launch from **Configure Simulation**. Starting from the main menu always uses the defaults.

## Saving and returning to the menu

**Town controls** shows the active seed, **Original** or **Copy** with a short ID for each copy, and the date and time of the last successful save. Choose **Save and Return to Main Menu** or select the **46** logo at the top left. Both wait for the browser to finish saving. If saving fails, the town stays open.

## Resuming or deleting a town

**Continue Simulation** and **Configure Simulation** list the same towns, most recently saved first. If several towns share a seed, compare their town clocks and the dates and times you last saved them. The list also shows neighbor and vehicle counts when available.

- **Resume** restores the saved residents, memories, decisions, population and traffic settings, behavior controls, clock, weather and event frequency. The pace, pause state and **Let the day unfold** setting also return. Older saves use defaults for missing settings.
- **Delete** asks for confirmation in the same row. Choose **Cancel** or press **Esc** to keep the town. **Delete Simulation** permanently removes only that save from this browser. Other towns with the same seed stay intact.

On resume, Maplewood rebuilds temporary appointments and parks vehicles. Residents can replan trips. Conversations and other activities in progress may end.

If the town is open in another tab, that tab's autosave cannot bring back a deleted town or overwrite a newer save.

## Changing seeds in town

Enter a different **Simulation Seed** in **Town controls**. An unused seed starts a fresh town at your current hour with your current controls. If the seed already has saved towns, choose one of these options.

- **Resume Existing Simulation** opens the selected original or copy at its own saved hour with its own settings.
- **Start New Simulation** creates a separate history using your current hour and controls. Existing saves stay intact.
- **Cancel** keeps you in the current town.

Maplewood saves the current town before switching.

## What changes when I move a control?

**Who lives here?** Pick a personality trait or starting need. The histogram divides the actual seeded population into five equal intervals from 0 to 1. For example, outgoing neighbors seek company more often and are more likely to accept invitations.

**If free to choose** shows the average chance of eating, resting, socializing, reading or exploring. Each neighbor gets five options at equal distance with no schedule, memory or location advantage. The preview converts each neighbor's scores to probabilities before averaging across the town. With zero neighbors there are no probabilities to report.

**Try it with seed 1946.** The default 240 neighbors have extraversion counts of 49, 42, 52, 55 and 42 from lowest to highest. Change only extraversion from **Uniform** to **Mostly high**. The average chance of socializing in this example rises from **40.1% to 50.2%**. Live decisions also depend on shifts, urgent needs, commitments, weather, travel and open destinations. The example illustrates the effect of one change without predicting the morning headcount at the café.

## Which distributions drive the example?

| Input | Current starting distribution | Effect in the preview |
| --- | --- | --- |
| Extraversion, agreeableness | Uniform from 0 to 1 | Socializing |
| Openness, curiosity, risk tolerance | Uniform from 0 to 1 | Openness favors reading, risk tolerance favors exploring, and curiosity favors both |
| Patience, generosity | Uniform from 0 to 1 | Patience favors rest and generosity adds a small weight to eating |
| Hunger, fatigue | Uniform from 0.12 to 0.65 and 0.10 to 0.60 respectively | Eating and resting |
| Social need, stimulation | Uniform from 0.10 to 0.70 and 0.15 to 0.60 respectively | Socializing, and reading or exploring |
| Personal activity preferences | Uniform from −0.5 to 0.5 per activity | Give each neighbor individual tastes. Leave these unchanged in the first version. |

**Uniform** reproduces the original generator. For each original draw `u`, **Mostly low** uses `u²`, **Centered** uses a symmetric triangular distribution, and **Mostly high** uses `1 − (1 − u)²`. The generator scales the result to the original range. Changing one shape leaves the other draws intact.

**Sociability** (0–2×, default 1×) scales the pull of company. Higher **Randomness** (0–1, default 0.50) spreads the odds across more choices. Both leave the starting histogram unchanged. The day cycle starts on, with speed and event frequency at 1×.

## How the preview and town stay aligned

[TownSetupPreview](../IsometricTownSimulation/Intelligence/TownSetupPreview.cs) and [IntelligenceWorld](../IsometricTownSimulation/Intelligence/IntelligenceWorld.cs) use the same [resident generator](../IsometricTownSimulation/Intelligence/ResidentGeneration.cs) with independent streams. The preview calls the game's utility and probability functions. Both execution modes receive [the same settings](../IsometricTownSimulation/Intelligence/TownSetupOptions.cs) before the first frame.

**Random** adds the current Unix time in milliseconds to a fresh random draw, maps the result into range and retries an immediate repeat. The displayed number drives both charts and the launch.

[Browser storage](../wwwroot/js/town-storage.js) keeps the original numeric seed keys and assigns separate keys to copies. Each save writes its settings, history and revision in one transaction. Legacy saves without a distribution profile use uniform draws.
