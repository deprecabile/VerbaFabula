namespace VerbaFabula.Core;

internal static class WikiSeed
{
    internal static IReadOnlyDictionary<string, string> Pages { get; } = new Dictionary<string, string>
    {
        ["pubblica/indice.md"] = """
            # Memoria del protagonista

            Da qui puoi ritrovare ciò che il protagonista ha appreso durante la campagna.

            ## Pagine

            - [Persone e gruppi](persone-e-gruppi.md)
            - [Luoghi](luoghi.md)
            - [Impegni e questioni aperte](impegni-e-questioni-aperte.md)
            """,
        ["pubblica/persone-e-gruppi.md"] = """
            # Persone e gruppi

            Annota nomi, legami e cambiamenti che il protagonista ha avuto modo di conoscere.

            ## Incontri e relazioni
            """,
        ["pubblica/luoghi.md"] = """
            # Luoghi

            Raccogli ciò che il protagonista conosce dei luoghi e potrà ritrovare tornando sul posto.

            ## Luoghi conosciuti
            """,
        ["pubblica/impegni-e-questioni-aperte.md"] = """
            # Impegni e questioni aperte

            Registra accordi, tempi previsti e domande del protagonista, con il turno in cui ne ha appreso l’esito.

            ## In corso

            ## Conclusi
            """,
        ["privata/indice.md"] = """
            # Memoria del Game Master

            Raccogli qui i collegamenti alle pagine necessarie per dare continuità al mondo.

            ## Pagine

            - [Continuità del mondo](continuita-del-mondo.md)
            """,
        ["privata/continuita-del-mondo.md"] = """
            # Continuità del mondo

            Conserva i fatti stabiliti dietro le quinte e le conseguenze da risolvere nelle prossime scene.

            ## Fatti e legami

            ## Sviluppi possibili
            """
    }.AsReadOnly();
}
