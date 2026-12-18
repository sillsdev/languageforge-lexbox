import {msg} from 'svelte-i18n-lingui';
import type {IEntry, IExampleSentence, ISense} from '$lib/dotnet-types';
import {vt, type ViewText} from './view-text';

interface FieldData {
  helpId: string;
  label: ViewText;
}

interface EntityData {
  $label: ViewText;
  [key: string]: FieldData | ViewText;
}

// Topic pages live directly under this root. `helpBaseUrl` points at the RoboHelp shell instead, so
// only this root is fetchable — see check-all-helps.manual.test.ts.
export const helpDocRoot = 'https://downloads.languagetechnology.org/fieldworks/Documentation/en/';

export const helpBaseUrl = `${helpDocRoot}index.htm#t=`;

type EntityModels = {entry: IEntry; sense: ISense; example: IExampleSentence};

// Model fields with no editor field. A new model field has to be added here or to entityConfig, so it can't be forgotten.
type NotEditorFields = {
  // homographNumber isn't shown anywhere yet
  entry: 'id' | 'deletedAt' | 'senses' | 'homographNumber';
  sense: 'id' | 'deletedAt' | 'entryId' | 'partOfSpeech' | 'exampleSentences';
  example: 'id' | 'deletedAt' | 'senseId';
};

// Editor fields stored on the entry: a sense's complex forms are entry.complexForms items with its componentSenseId.
// They aren't view fields: each shows exactly when the entry field of the same id does.
const borrowedFieldIds = {sense: ['complexForms']} as const;
type BorrowedFields = {
  entry: never;
  sense: typeof borrowedFieldIds.sense[number];
  example: never;
};

type EditorFields<E extends keyof EntityModels> = {$label: ViewText} &
  Record<Exclude<keyof EntityModels[E], NotEditorFields[E]> | BorrowedFields[E], FieldData>;

export const entityConfig = {
  entry: {
    $label: vt(msg`Entry`, msg`Word`),
    lexemeForm: {
      label: vt(msg`Lexeme form`, msg`Word`),
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Entry_level_fields/Lexeme_Form_field.htm',
    },
    morphType: {
      label: msg`Morph type`,
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Alternate_Forms_level_flds/Morph_type_fld_allomorph.htm',
    },
    citationForm: {
      label: vt(msg`Citation form`, msg`Display as`),
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Entry_level_fields/Citation_Form_field.htm',
    },
    complexForms: {
      label: vt(msg`Complex forms`, msg`Part of`),
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Entry_level_fields/Complex_Forms_entry.htm',
    },
    complexFormTypes: {
      label: vt(msg`Complex form types`, msg`Uses components as`),
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Entry_level_fields/Complex_Form_Type_field.htm',
    },
    components: {
      label: msg`Components`,
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Entry_level_fields/Components_field.htm',
    },
    literalMeaning: {
      label: msg`Literal meaning`,
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Entry_level_fields/Literal_Meaning_field.htm',
    },
    note: {
      label: msg`Note`,
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Entry_level_fields/Note_field.htm',
    },
    publishIn: {
      label: vt(msg`Publish Entry in`, msg`Publish Word in`),
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Publication_Settings_flds/Publish_In_(Publication_Settings).htm',
    },
  },
  sense: {
    $label: vt(msg`Sense`, msg`Meaning`),
    gloss: {
      label: msg`Gloss`,
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Sense_level_fields/Gloss_field_Sense.htm',
    },
    definition: {
      label: msg`Definition`,
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Sense_level_fields/definition_field.htm',
    },
    partOfSpeechId: {
      label: vt(msg`Grammatical info.`, msg`Part of speech`),
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Sense_level_fields/Grammatical_Info_field.htm',
    },
    semanticDomains: {
      label: msg`Semantic domains`,
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Sense_level_fields/semantic_domains_field.htm',
    },
    complexForms: {
      label: vt(msg`Complex forms`, msg`Part of`),
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Sense_level_fields/Complex_Forms_sense.htm',
    },
    pictures: {
      label: msg`Pictures`,
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Sense_level_fields/Picture_field.htm',
    },
  },
  example: {
    $label: msg`Example`,
    sentence: {
      label: msg`Sentence`,
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Sense_level_fields/example_field.htm',
    },
    translations: {
      label: msg`Translation`,
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Sense_level_fields/Translation_field.htm',
    },
    reference: {
      label: msg`Reference`,
      helpId: 'User_Interface/Field_Descriptions/Lexicon/Lexicon_Edit_fields/Sense_level_fields/Reference_field.htm',
    },
  },
} as const satisfies {[E in keyof EntityModels]: EditorFields<E>};

export type EntityType = keyof typeof entityConfig;
export type EntityFields<T extends EntityType> = Exclude<keyof (typeof entityConfig[T]), '$label'> & string;
export type EntityConfig<T extends EntityType> = {$label: ViewText} & Record<EntityFields<T>, FieldData> & EntityData;
export type ViewFieldId<T extends EntityType> = Exclude<EntityFields<T>, BorrowedFields[T]>;
export type EntryFieldId = ViewFieldId<'entry'>;
export type SenseFieldId = ViewFieldId<'sense'>;
export type ExampleFieldId = ViewFieldId<'example'>;
export type FieldId = EntryFieldId | SenseFieldId | ExampleFieldId;

export function getEntityConfig<T extends EntityType>(entityType: T): EntityConfig<T> {
  return entityConfig[entityType] as EntityConfig<T>;
}

export function isBorrowedField(entityType: EntityType, fieldId: string): fieldId is BorrowedFields['sense'] {
  return entityType === 'sense' && (borrowedFieldIds.sense as readonly string[]).includes(fieldId);
}

export function entityFieldIds<T extends EntityType>(entityType: T): EntityFields<T>[] {
  return Object.keys(entityConfig[entityType]).filter((k): k is EntityFields<T> => k !== '$label');
}
